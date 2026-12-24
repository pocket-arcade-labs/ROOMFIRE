// ROOMFIRE native clip encoder (iOS): NV12 frames + float PCM -> H.264/HEVC + AAC in .mp4 files.
//
// Modes
//   single file   segmentSeconds == 0: `path` is the output file.
//   segmented     segmentSeconds > 0: `path` is a prefix; files are <prefix>_00000.mp4, ... Each segment
//                 starts on a new writer (so on a key frame) once the previous one is `segmentSeconds` long.
//   offline       realtime == 0: no picture and no sound is dropped; callers poll RoomfireRec_CanAcceptVideo.
// Timestamps are microseconds on the recording clock (0 = first frame). Audio PTS is derived from the
// sample count per track, on the same clock. Every append runs on one serial queue; callers' buffers are
// copied before returning.
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <VideoToolbox/VideoToolbox.h>
#include <atomic>

enum { kStateIdle = 0, kStateRecording = 1, kStateFinishing = 2, kStateDone = 3, kStateFailed = -1 };
static const int kMaxTracks = 2;
static const int kMaxSegments = 1024;

@interface RFSegment : NSObject
@property(nonatomic, strong) AVAssetWriter *writer;
@property(nonatomic, strong) AVAssetWriterInput *video;
@property(nonatomic, strong) AVAssetWriterInputPixelBufferAdaptor *adaptor;
@property(nonatomic, strong) NSMutableArray<AVAssetWriterInput *> *audio;
@property(nonatomic) BOOL started;
@end
@implementation RFSegment
@end

static dispatch_queue_t sQueue;
static RFSegment *sCurrent;
static std::atomic<int> sState(kStateIdle);
static std::atomic<int> sPendingFrames(0);
static std::atomic<int> sOpenWriters(0);
static std::atomic<bool> sAnyFailure(false);
static bool sGaveUp; // on the queue only
static NSString *sPath;
static int sWidth, sHeight, sFps, sBitrate, sChannels, sSampleRate, sAudioBitrate, sTracks;
static BOOL sHevc, sRealtime;
static double sSegmentSeconds;
static int64_t sAudioFrames[kMaxTracks];
static CMAudioFormatDescriptionRef sAudioFormat;
static int64_t sLastVideoPts = -1;
static int sSegmentCount;
static int64_t sSegStart[kMaxSegments], sSegEnd[kMaxSegments];

static void MarkFailed(NSString *why, NSError *err)
{
    NSLog(@"[ROOMFIRE] recorder: %@ %@", why, err);
    sAnyFailure = true;
}

// An input takes more only while it is ready. In real time what comes meanwhile is dropped. Offline the queue waits, as on
// Android, up to 2 s; after that in vain it waits again only once something was taken.
static bool Takes(RFSegment *s, AVAssetWriterInput *input)
{
    for (int waits = 0; !sRealtime && !sGaveUp && !input.readyForMoreMediaData && s.writer.status == AVAssetWriterStatusWriting; waits++)
    {
        if (waits == 400) sGaveUp = true;
        else [NSThread sleepForTimeInterval:0.005];
    }
    if (!input.readyForMoreMediaData) return false;
    sGaveUp = false;
    return true;
}

extern "C" int RoomfireRec_HevcSupported(void)
{
    return VTIsHardwareDecodeSupported(kCMVideoCodecType_HEVC) ? 1 : 0;
}

static NSString *SegmentPath(int index)
{
    if (sSegmentSeconds <= 0) return sPath;
    return [NSString stringWithFormat:@"%@_%05d.mp4", sPath, index];
}

static RFSegment *OpenSegment(int index)
{
    NSURL *url = [NSURL fileURLWithPath:SegmentPath(index)];
    [[NSFileManager defaultManager] removeItemAtURL:url error:nil];
    NSError *err = nil;
    RFSegment *s = [RFSegment new];
    s.writer = [[AVAssetWriter alloc] initWithURL:url fileType:AVFileTypeMPEG4 error:&err];
    if (!s.writer) { MarkFailed(@"writer", err); return nil; }
    // That writes the file a second time when it closes. A match's own stay on the phone, and have to be whole at once when a call comes.
    s.writer.shouldOptimizeForNetworkUse = sSegmentSeconds <= 0;

    NSString *codec = (sHevc && RoomfireRec_HevcSupported()) ? AVVideoCodecTypeHEVC : AVVideoCodecTypeH264;
    NSMutableDictionary *compression = [@{
        AVVideoAverageBitRateKey: @(sBitrate),
        AVVideoExpectedSourceFrameRateKey: @(sFps),
        AVVideoMaxKeyFrameIntervalKey: @(sFps),
    } mutableCopy];
    if ([codec isEqualToString:AVVideoCodecTypeH264])
        compression[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel;
    NSDictionary *video = @{
        AVVideoCodecKey: codec,
        AVVideoWidthKey: @(sWidth),
        AVVideoHeightKey: @(sHeight),
        AVVideoCompressionPropertiesKey: compression,
        AVVideoColorPropertiesKey: @{
            AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
            AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
            AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
        },
    };
    s.video = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:video];
    s.video.expectsMediaDataInRealTime = sRealtime;
    NSDictionary *pb = @{
        (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange),
        (id)kCVPixelBufferWidthKey: @(sWidth),
        (id)kCVPixelBufferHeightKey: @(sHeight),
        (id)kCVPixelBufferIOSurfacePropertiesKey: @{},
    };
    s.adaptor = [AVAssetWriterInputPixelBufferAdaptor assetWriterInputPixelBufferAdaptorWithAssetWriterInput:s.video
                                                                                 sourcePixelBufferAttributes:pb];
    if (![s.writer canAddInput:s.video]) { MarkFailed(@"video input", nil); return nil; }
    [s.writer addInput:s.video];

    s.audio = [NSMutableArray array];
    if (sAudioFormat)
    {
        AudioChannelLayout layout = {0};
        layout.mChannelLayoutTag = sChannels == 1 ? kAudioChannelLayoutTag_Mono : kAudioChannelLayoutTag_Stereo;
        for (int t = 0; t < sTracks; t++)
        {
            NSDictionary *audio = @{
                AVFormatIDKey: @(kAudioFormatMPEG4AAC),
                AVSampleRateKey: @(sSampleRate),
                AVNumberOfChannelsKey: @(sChannels),
                AVEncoderBitRateKey: @(sAudioBitrate),
                AVChannelLayoutKey: [NSData dataWithBytes:&layout length:sizeof(layout)],
            };
            AVAssetWriterInput *in = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:audio];
            in.expectsMediaDataInRealTime = sRealtime;
            if ([s.writer canAddInput:in]) { [s.writer addInput:in]; [s.audio addObject:in]; }
        }
    }
    if (![s.writer startWriting]) { MarkFailed(@"startWriting", s.writer.error); return nil; }
    sOpenWriters++;
    return s;
}

// Only a file that closed well gets its end, so callers leave the others out.
static void CloseSegment(RFSegment *s, int index, int64_t endPts)
{
    if (!s) return;
    // A writer that has failed (the disk is full, or the app left the screen) throws when it is told to finish.
    @try
    {
        if (s.started && s.writer.status == AVAssetWriterStatusWriting)
        {
            [s.video markAsFinished];
            for (AVAssetWriterInput *a in s.audio) [a markAsFinished];
            [s.writer finishWritingWithCompletionHandler:^{
                if (s.writer.status != AVAssetWriterStatusCompleted) MarkFailed(@"finish", s.writer.error);
                else if (index >= 0 && index < kMaxSegments) sSegEnd[index] = endPts;
                sOpenWriters--;
            }];
            return;
        }
        if (s.writer.status == AVAssetWriterStatusWriting) [s.writer cancelWriting];
        else MarkFailed(@"write", s.writer.error);
    }
    @catch (NSException *e) { MarkFailed(e.reason, s.writer.error); }
    sOpenWriters--;
}

extern "C" int RoomfireRec_Begin(const char *path, int w, int h, int fps, int bitrate, int hevc,
                                 int sampleRate, int channels, int audioBitrate,
                                 int audioTracks, float segmentSeconds, int realtime)
{
    if (sState == kStateRecording || sState == kStateFinishing) return 0;
    if (!sQueue) sQueue = dispatch_queue_create("com.pocketarcade.roomfire.recorder", DISPATCH_QUEUE_SERIAL);
    sPath = [NSString stringWithUTF8String:path];
    sWidth = w; sHeight = h; sFps = fps; sBitrate = bitrate; sHevc = hevc != 0;
    sSampleRate = sampleRate; sChannels = channels; sAudioBitrate = audioBitrate;
    sTracks = (sampleRate > 0 && channels > 0) ? MAX(0, MIN(audioTracks, kMaxTracks)) : 0;
    sSegmentSeconds = segmentSeconds;
    sRealtime = realtime != 0;
    sAnyFailure = false;
    sGaveUp = false;
    sPendingFrames = 0;
    sLastVideoPts = -1;
    sSegmentCount = 0;
    for (int t = 0; t < kMaxTracks; t++) sAudioFrames[t] = 0;

    if (sAudioFormat) { CFRelease(sAudioFormat); sAudioFormat = NULL; }
    if (sTracks > 0)
    {
        AudioChannelLayout layout = {0};
        layout.mChannelLayoutTag = channels == 1 ? kAudioChannelLayoutTag_Mono : kAudioChannelLayoutTag_Stereo;
        AudioStreamBasicDescription asbd = {0};
        asbd.mSampleRate = sampleRate;
        asbd.mFormatID = kAudioFormatLinearPCM;
        asbd.mFormatFlags = kAudioFormatFlagIsFloat | kAudioFormatFlagIsPacked;
        asbd.mChannelsPerFrame = channels;
        asbd.mBitsPerChannel = 32;
        asbd.mBytesPerFrame = 4 * channels;
        asbd.mFramesPerPacket = 1;
        asbd.mBytesPerPacket = asbd.mBytesPerFrame;
        CMAudioFormatDescriptionCreate(kCFAllocatorDefault, &asbd, sizeof(layout), &layout, 0, NULL, NULL, &sAudioFormat);
    }

    sCurrent = OpenSegment(0);
    if (!sCurrent) { sState = kStateFailed; return 0; }
    sSegStart[0] = -1; sSegEnd[0] = -1;
    sSegmentCount = 1;
    sState = kStateRecording;
    return 1;
}

extern "C" int RoomfireRec_CanAcceptVideo(void)
{
    if (sState != kStateRecording) return 0;
    if (sPendingFrames.load() >= 3) return 0;
    RFSegment *s = sCurrent;
    // The first picture starts the file, so it is not kept waiting for one that is ready. One that has failed never gets ready
    // again: the caller goes on to its end, and hears of it there.
    return (s && (!s.started || s.video.readyForMoreMediaData || s.writer.status == AVAssetWriterStatusFailed)) ? 1 : 0;
}

extern "C" void RoomfireRec_PushVideo(const uint8_t *nv12, int length, long long ptsMicros)
{
    if (sState != kStateRecording || length < sWidth * sHeight * 3 / 2) return;
    if (sRealtime && sPendingFrames.load() >= 3) return; // encoder behind: drop, never stall the game
    RFSegment *seg = sCurrent;
    CVPixelBufferPoolRef pool = seg.adaptor.pixelBufferPool;
    CVPixelBufferRef buffer = NULL;
    if (pool) CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &buffer);
    else
    {
        NSDictionary *attrs = @{ (id)kCVPixelBufferIOSurfacePropertiesKey: @{} };
        CVPixelBufferCreate(kCFAllocatorDefault, sWidth, sHeight, kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
                            (__bridge CFDictionaryRef)attrs, &buffer);
    }
    if (!buffer) return;

    CVPixelBufferLockBaseAddress(buffer, 0);
    uint8_t *y = (uint8_t *)CVPixelBufferGetBaseAddressOfPlane(buffer, 0);
    size_t yStride = CVPixelBufferGetBytesPerRowOfPlane(buffer, 0);
    for (int r = 0; r < sHeight; r++) memcpy(y + r * yStride, nv12 + r * sWidth, sWidth);
    uint8_t *uv = (uint8_t *)CVPixelBufferGetBaseAddressOfPlane(buffer, 1);
    size_t uvStride = CVPixelBufferGetBytesPerRowOfPlane(buffer, 1);
    const uint8_t *srcUv = nv12 + sWidth * sHeight;
    for (int r = 0; r < sHeight / 2; r++) memcpy(uv + r * uvStride, srcUv + r * sWidth, sWidth);
    CVPixelBufferUnlockBaseAddress(buffer, 0);

    sPendingFrames++;
    dispatch_async(sQueue, ^{
        if ((sState == kStateRecording || sState == kStateFinishing) && ptsMicros > sLastVideoPts)
        {
            // Segment rotation: start a new file once the current one is long enough.
            int idx = sSegmentCount - 1;
            if (sSegmentSeconds > 0 && sCurrent.started && sSegStart[idx] >= 0 &&
                ptsMicros - sSegStart[idx] >= (int64_t)(sSegmentSeconds * 1e6) && sSegmentCount < kMaxSegments)
            {
                CloseSegment(sCurrent, idx, sLastVideoPts);
                sCurrent = OpenSegment(sSegmentCount);
                if (sCurrent) { sSegStart[sSegmentCount] = -1; sSegEnd[sSegmentCount] = -1; sSegmentCount++; }
            }
            RFSegment *s = sCurrent;
            if (s && s.writer.status == AVAssetWriterStatusWriting)
            {
                if (!s.started)
                {
                    [s.writer startSessionAtSourceTime:CMTimeMake(ptsMicros, 1000000)];
                    s.started = YES;
                    sSegStart[sSegmentCount - 1] = ptsMicros;
                }
                if (Takes(s, s.video))
                {
                    if ([s.adaptor appendPixelBuffer:buffer withPresentationTime:CMTimeMake(ptsMicros, 1000000)])
                        sLastVideoPts = ptsMicros;
                    else
                        MarkFailed(@"append video", s.writer.error);
                }
            }
        }
        CVPixelBufferRelease(buffer);
        sPendingFrames--;
    });
}

extern "C" void RoomfireRec_PushAudio(int track, const float *samples, int sampleCount)
{
    if (sState != kStateRecording || !sAudioFormat || track < 0 || track >= sTracks || sampleCount <= 0) return;
    size_t bytes = (size_t)sampleCount * sizeof(float);
    int frames = sampleCount / sChannels;
    CMBlockBufferRef block = NULL;
    if (CMBlockBufferCreateWithMemoryBlock(kCFAllocatorDefault, NULL, bytes, kCFAllocatorDefault, NULL, 0, bytes,
                                           kCMBlockBufferAssureMemoryNowFlag, &block) != kCMBlockBufferNoErr) return;
    CMBlockBufferReplaceDataBytes(samples, block, 0, bytes);
    int64_t start = sAudioFrames[track];
    sAudioFrames[track] += frames;
    CMSampleBufferRef sample = NULL;
    CMAudioSampleBufferCreateWithPacketDescriptions(kCFAllocatorDefault, block, true, NULL, NULL, sAudioFormat, frames,
                                               CMTimeMake(start, sSampleRate), NULL, &sample);
    CFRelease(block);
    if (!sample) return;
    dispatch_async(sQueue, ^{
        RFSegment *s = sCurrent;
        if (s && s.started && track < (int)s.audio.count && Takes(s, s.audio[track]))
            [s.audio[track] appendSampleBuffer:sample];
        CFRelease(sample);
    });
}

extern "C" void RoomfireRec_End(void)
{
    if (sState != kStateRecording) return;
    sState = kStateFinishing;
    dispatch_async(sQueue, ^{
        CloseSegment(sCurrent, sSegmentCount - 1, sLastVideoPts);
        sCurrent = nil;
        // Wait for every writer's completion handler off the queue.
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
            while (sOpenWriters.load() > 0) [NSThread sleepForTimeInterval:0.02];
            sState = (sAnyFailure.load() || sLastVideoPts < 0) ? kStateFailed : kStateDone;
        });
    });
}

extern "C" int RoomfireRec_State(void) { return sState; }
extern "C" int RoomfireRec_SegmentCount(void) { return sSegmentCount; }
extern "C" long long RoomfireRec_SegmentStart(int i) { return (i >= 0 && i < sSegmentCount) ? sSegStart[i] : -1; }
extern "C" long long RoomfireRec_SegmentEnd(int i) { return (i >= 0 && i < sSegmentCount) ? sSegEnd[i] : -1; }

// ---- Lossless concatenation (creator mode): joins segment files into one .mp4 without re-encoding.
static std::atomic<int> sConcatState(kStateIdle);

extern "C" void RoomfireRec_Concat(const char *listNewlineSeparated, const char *outPath)
{
    sConcatState = kStateRecording;
    NSArray<NSString *> *paths = [[NSString stringWithUTF8String:listNewlineSeparated] componentsSeparatedByString:@"\n"];
    NSString *out = [NSString stringWithUTF8String:outPath];
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
        AVMutableComposition *comp = [AVMutableComposition composition];
        CMTime cursor = kCMTimeZero;
        for (NSString *p in paths)
        {
            if (p.length == 0) continue;
            AVURLAsset *asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:p] options:nil];
            NSError *err = nil;
            if (![comp insertTimeRange:CMTimeRangeMake(kCMTimeZero, asset.duration) ofAsset:asset atTime:cursor error:&err])
            {
                NSLog(@"[ROOMFIRE] concat insert failed: %@", err);
                continue;
            }
            cursor = CMTimeAdd(cursor, asset.duration);
        }
        [[NSFileManager defaultManager] removeItemAtPath:out error:nil];
        AVAssetExportSession *ex = [[AVAssetExportSession alloc] initWithAsset:comp presetName:AVAssetExportPresetPassthrough];
        ex.outputURL = [NSURL fileURLWithPath:out];
        ex.outputFileType = AVFileTypeMPEG4;
        [ex exportAsynchronouslyWithCompletionHandler:^{
            sConcatState = ex.status == AVAssetExportSessionStatusCompleted ? kStateDone : kStateFailed;
            if (ex.error) NSLog(@"[ROOMFIRE] concat export failed: %@", ex.error);
        }];
    });
}

extern "C" int RoomfireRec_ConcatState(void) { return sConcatState; }
