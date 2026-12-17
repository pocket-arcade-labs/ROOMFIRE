// ROOMFIRE native clip encoder (iOS): NV12 frames + float PCM -> H.264/HEVC + AAC in an .mp4.
// All appends happen on one serial queue; callers' buffers are copied before returning.
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#import <VideoToolbox/VideoToolbox.h>

enum { kStateIdle = 0, kStateRecording = 1, kStateFinishing = 2, kStateDone = 3, kStateFailed = -1 };

static dispatch_queue_t sQueue;
static AVAssetWriter *sWriter;
static AVAssetWriterInput *sVideoIn;
static AVAssetWriterInput *sAudioIn;
static AVAssetWriterInputPixelBufferAdaptor *sAdaptor;
static CMAudioFormatDescriptionRef sAudioFormat;
static volatile int sState = kStateIdle;
static int sWidth, sHeight, sChannels, sSampleRate;
static int64_t sAudioFrames;
static int64_t sLastVideoPts = -1;
static BOOL sSessionStarted;

static void Fail(NSString *why)
{
    NSLog(@"[ROOMFIRE] recorder failed: %@ %@", why, sWriter.error);
    sState = kStateFailed;
}

extern "C" int RoomfireRec_HevcSupported(void)
{
    if (@available(iOS 11.0, *))
        return VTIsHardwareDecodeSupported(kCMVideoCodecType_HEVC) ? 1 : 0;
    return 0;
}

extern "C" int RoomfireRec_Begin(const char *path, int w, int h, int fps, int bitrate, int hevc,
                                 int sampleRate, int channels, int audioBitrate)
{
    if (sState == kStateRecording || sState == kStateFinishing) return 0;
    if (!sQueue) sQueue = dispatch_queue_create("com.pocketarcade.roomfire.recorder", DISPATCH_QUEUE_SERIAL);

    NSURL *url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    [[NSFileManager defaultManager] removeItemAtURL:url error:nil];
    NSError *err = nil;
    sWriter = [[AVAssetWriter alloc] initWithURL:url fileType:AVFileTypeMPEG4 error:&err];
    if (!sWriter) { Fail(err.localizedDescription); return 0; }
    sWriter.shouldOptimizeForNetworkUse = YES;

    NSString *codec = (hevc && RoomfireRec_HevcSupported()) ? AVVideoCodecTypeHEVC : AVVideoCodecTypeH264;
    NSMutableDictionary *compression = [@{
        AVVideoAverageBitRateKey: @(bitrate),
        AVVideoExpectedSourceFrameRateKey: @(fps),
        AVVideoMaxKeyFrameIntervalKey: @(fps),
    } mutableCopy];
    if ([codec isEqualToString:AVVideoCodecTypeH264])
        compression[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel;
    NSDictionary *video = @{
        AVVideoCodecKey: codec,
        AVVideoWidthKey: @(w),
        AVVideoHeightKey: @(h),
        AVVideoCompressionPropertiesKey: compression,
        AVVideoColorPropertiesKey: @{
            AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
            AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
            AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2,
        },
    };
    sVideoIn = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:video];
    sVideoIn.expectsMediaDataInRealTime = YES;
    NSDictionary *pb = @{
        (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange),
        (id)kCVPixelBufferWidthKey: @(w),
        (id)kCVPixelBufferHeightKey: @(h),
        (id)kCVPixelBufferIOSurfacePropertiesKey: @{},
    };
    sAdaptor = [AVAssetWriterInputPixelBufferAdaptor assetWriterInputPixelBufferAdaptorWithAssetWriterInput:sVideoIn
                                                                               sourcePixelBufferAttributes:pb];
    if (![sWriter canAddInput:sVideoIn]) { Fail(@"video input"); return 0; }
    [sWriter addInput:sVideoIn];

    sAudioIn = nil;
    if (sAudioFormat) { CFRelease(sAudioFormat); sAudioFormat = NULL; }
    if (sampleRate > 0 && channels > 0)
    {
        AudioChannelLayout layout = {0};
        layout.mChannelLayoutTag = channels == 1 ? kAudioChannelLayoutTag_Mono : kAudioChannelLayoutTag_Stereo;
        NSDictionary *audio = @{
            AVFormatIDKey: @(kAudioFormatMPEG4AAC),
            AVSampleRateKey: @(sampleRate),
            AVNumberOfChannelsKey: @(channels),
            AVEncoderBitRateKey: @(audioBitrate),
            AVChannelLayoutKey: [NSData dataWithBytes:&layout length:sizeof(layout)],
        };
        sAudioIn = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:audio];
        sAudioIn.expectsMediaDataInRealTime = YES;
        if ([sWriter canAddInput:sAudioIn]) [sWriter addInput:sAudioIn]; else sAudioIn = nil;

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

    if (![sWriter startWriting]) { Fail(@"startWriting"); return 0; }
    sWidth = w; sHeight = h; sChannels = channels; sSampleRate = sampleRate;
    sAudioFrames = 0;
    sLastVideoPts = -1;
    sSessionStarted = NO;
    sState = kStateRecording;
    return 1;
}

extern "C" void RoomfireRec_PushVideo(const uint8_t *nv12, int length, long long ptsMicros)
{
    if (sState != kStateRecording || length < sWidth * sHeight * 3 / 2) return;
    CVPixelBufferPoolRef pool = sAdaptor.pixelBufferPool;
    if (!pool) return;
    CVPixelBufferRef buffer = NULL;
    if (CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &buffer) != kCVReturnSuccess) return;

    CVPixelBufferLockBaseAddress(buffer, 0);
    uint8_t *y = (uint8_t *)CVPixelBufferGetBaseAddressOfPlane(buffer, 0);
    size_t yStride = CVPixelBufferGetBytesPerRowOfPlane(buffer, 0);
    for (int r = 0; r < sHeight; r++) memcpy(y + r * yStride, nv12 + r * sWidth, sWidth);
    uint8_t *uv = (uint8_t *)CVPixelBufferGetBaseAddressOfPlane(buffer, 1);
    size_t uvStride = CVPixelBufferGetBytesPerRowOfPlane(buffer, 1);
    const uint8_t *srcUv = nv12 + sWidth * sHeight;
    for (int r = 0; r < sHeight / 2; r++) memcpy(uv + r * uvStride, srcUv + r * sWidth, sWidth);
    CVPixelBufferUnlockBaseAddress(buffer, 0);

    dispatch_async(sQueue, ^{
        if (sState == kStateRecording || sState == kStateFinishing)
        {
            if (!sSessionStarted) { [sWriter startSessionAtSourceTime:kCMTimeZero]; sSessionStarted = YES; }
            if (ptsMicros > sLastVideoPts && sVideoIn.readyForMoreMediaData)
            {
                if ([sAdaptor appendPixelBuffer:buffer withPresentationTime:CMTimeMake(ptsMicros, 1000000)])
                    sLastVideoPts = ptsMicros;
                else
                    Fail(@"append video");
            }
        }
        CVPixelBufferRelease(buffer);
    });
}

extern "C" void RoomfireRec_PushAudio(const float *samples, int sampleCount)
{
    if (sState != kStateRecording || !sAudioIn || !sAudioFormat || sampleCount <= 0) return;
    size_t bytes = (size_t)sampleCount * sizeof(float);
    int frames = sampleCount / sChannels;
    CMBlockBufferRef block = NULL;
    if (CMBlockBufferCreateWithMemoryBlock(kCFAllocatorDefault, NULL, bytes, kCFAllocatorDefault, NULL, 0, bytes,
                                           kCMBlockBufferAssureMemoryNowFlag, &block) != kCMBlockBufferNoErr) return;
    CMBlockBufferReplaceDataBytes(samples, block, 0, bytes);
    int64_t start = sAudioFrames;
    sAudioFrames += frames;
    CMSampleBufferRef sample = NULL;
    CMSampleBufferCreateWithPacketDescriptions(kCFAllocatorDefault, block, true, NULL, NULL, sAudioFormat, frames,
                                               CMTimeMake(start, sSampleRate), NULL, &sample);
    CFRelease(block);
    if (!sample) return;
    dispatch_async(sQueue, ^{
        if (sSessionStarted && (sState == kStateRecording || sState == kStateFinishing) && sAudioIn.readyForMoreMediaData)
            [sAudioIn appendSampleBuffer:sample];
        CFRelease(sample);
    });
}

extern "C" void RoomfireRec_End(void)
{
    if (sState != kStateRecording) return;
    sState = kStateFinishing;
    dispatch_async(sQueue, ^{
        if (!sSessionStarted) { [sWriter cancelWriting]; Fail(@"no frames"); return; }
        [sVideoIn markAsFinished];
        [sAudioIn markAsFinished];
        [sWriter finishWritingWithCompletionHandler:^{
            sState = sWriter.status == AVAssetWriterStatusCompleted ? kStateDone : kStateFailed;
        }];
    });
}

extern "C" int RoomfireRec_State(void) { return sState; }
