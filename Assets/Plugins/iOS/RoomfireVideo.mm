// Reads a video that the game has recorded, one picture at a time and each with its time, for its other versions and
// the recap. A request returns at once; a queue of its own works on it until the state is no longer kWorking.
// Times are microseconds from the video's first picture. The pictures are NV12, top row first.
#import <AVFoundation/AVFoundation.h>
#import <CoreMedia/CoreMedia.h>
#import <CoreVideo/CoreVideo.h>
#include <algorithm>
#include <atomic>
#include <cstring>
#include <utility>
#include <vector>

#if !__has_feature(objc_arc)
#error "The game's own code for iPhones counts on ARC."
#endif

static const int kWorking = 0, kReady = 1, kEnd = 2, kFailed = -1;
// A jump begins so much before its target: the picture that a player shows at that time can be an older one (us).
static const int64_t kBefore = 1000000;

static int64_t Micros(CMTime t) { return CMTIME_IS_NUMERIC(t) ? CMTimeConvertScale(t, 1000000, kCMTimeRoundingMethod_RoundHalfAwayFromZero).value : 0; }

@interface RFVideo : NSObject
{
@public
    dispatch_queue_t queue;
    std::atomic<int> state;
    std::atomic<bool> closed;
    // Of the picture at hand; the game reads them only while the state is kReady, the queue writes them only while it is not.
    int64_t time, length;
    int width, height;
    std::vector<uint8_t> picture;
    // The rest belongs to the queue.
    AVURLAsset *asset;
    AVAssetTrack *track;
    AVAssetReader *reader;
    AVAssetReaderTrackOutput *output;
    CMSampleBufferRef held; // a picture that was read, and nobody has asked for yet
}
@end

@implementation RFVideo

- (void)dealloc
{
    if (held) CFRelease(held);
}

- (BOOL)open:(NSString *)path
{
    asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:path] options:nil];
    track = [asset tracksWithMediaType:AVMediaTypeVideo].firstObject;
    if (!track) return NO;
    length = Micros(track.timeRange.duration);
    return YES;
}

// A reader goes one way only, so every jump takes a new one.
- (BOOL)readFrom:(int64_t)micros
{
    if (held) CFRelease(held);
    held = NULL;
    [reader cancelReading];
    NSError *error = nil;
    reader = [AVAssetReader assetReaderWithAsset:asset error:&error];
    output = [AVAssetReaderTrackOutput assetReaderTrackOutputWithTrack:track outputSettings:@{
        (id)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange),
    }];
    output.alwaysCopiesSampleData = NO;
    if (reader && [reader canAddOutput:output])
    {
        [reader addOutput:output];
        reader.timeRange = CMTimeRangeMake(CMTimeMake(std::max<int64_t>(0, micros), 1000000), kCMTimePositiveInfinity);
        if ([reader startReading]) return YES;
    }
    NSLog(@"[ROOMFIRE] the video cannot be read: %@", reader.error ?: error);
    return NO;
}

// The next one with a picture in it, to be released by the caller; NULL when there is none.
- (CMSampleBufferRef)copySample
{
    CMSampleBufferRef sample = [output copyNextSampleBuffer];
    while (sample && !CMSampleBufferGetImageBuffer(sample))
    {
        CFRelease(sample);
        sample = [output copyNextSampleBuffer];
    }
    return sample;
}

// Copies a picture and lets go of it.
- (int)take:(CMSampleBufferRef)sample
{
    CVPixelBufferRef buffer = CMSampleBufferGetImageBuffer(sample);
    if (CVPixelBufferLockBaseAddress(buffer, kCVPixelBufferLock_ReadOnly) != kCVReturnSuccess)
    {
        CFRelease(sample);
        return kFailed;
    }
    width = (int)CVPixelBufferGetWidth(buffer) & ~1;
    height = (int)CVPixelBufferGetHeight(buffer) & ~1;
    picture.resize((size_t)width * height * 3 / 2);
    uint8_t *to = picture.data();
    for (int plane = 0; plane < 2; plane++)
    {
        const uint8_t *from = (const uint8_t *)CVPixelBufferGetBaseAddressOfPlane(buffer, plane);
        size_t stride = CVPixelBufferGetBytesPerRowOfPlane(buffer, plane);
        for (int r = 0; r < (plane == 0 ? height : height / 2); r++, to += width) std::memcpy(to, from + r * stride, width);
    }
    CVPixelBufferUnlockBaseAddress(buffer, kCVPixelBufferLock_ReadOnly);
    time = Micros(CMSampleBufferGetPresentationTimeStamp(sample));
    CFRelease(sample);
    return kReady;
}

// Without a jump the next picture; a jump brings the last one that is not later than its target, or the first there is.
- (int)find:(BOOL)jump target:(int64_t)target
{
    if (jump ? ![self readFrom:target - kBefore] : !reader && ![self readFrom:0]) return kFailed;
    CMSampleBufferRef best = NULL;
    if (!jump) std::swap(best, held);
    while (!closed && (jump || !best))
    {
        CMSampleBufferRef sample = [self copySample];
        if (!sample) break;
        int64_t at = Micros(CMSampleBufferGetPresentationTimeStamp(sample));
        if (jump && best && at > target)
        {
            held = sample;
            break;
        }
        if (!jump && at <= time)
        {
            CFRelease(sample);
            continue;
        }
        if (best) CFRelease(best);
        best = sample;
        if (at > target) break;
    }
    if (best) return [self take:best];
    if (reader.status == AVAssetReaderStatusCompleted) return kEnd;
    NSLog(@"[ROOMFIRE] reading the video ended: %@", reader.error);
    return kFailed;
}

- (void)ask:(BOOL)jump target:(int64_t)target
{
    state = kWorking;
    dispatch_async(queue, ^{
        @autoreleasepool { self->state = [self find:jump target:target]; }
    });
}
@end

extern "C" void *RoomfireVideo_Open(const char *path)
{
    RFVideo *v = [RFVideo new];
    NSString *file = [NSString stringWithUTF8String:path];
    v->time = -1;
    v->state = kWorking;
    v->closed = false;
    v->queue = dispatch_queue_create("com.pocketarcade.roomfire.video", DISPATCH_QUEUE_SERIAL);
    dispatch_async(v->queue, ^{
        @autoreleasepool { v->state = [v open:file] ? kReady : kFailed; }
    });
    return (void *)CFBridgingRetain(v);
}

// Asks for the picture after the one at hand.
extern "C" void RoomfireVideo_Next(void *video) { [(__bridge RFVideo *)video ask:NO target:0]; }
// Asks for the picture that a player shows at a time.
extern "C" void RoomfireVideo_Seek(void *video, long long micros) { [(__bridge RFVideo *)video ask:YES target:micros]; }
extern "C" int RoomfireVideo_State(void *video) { return ((__bridge RFVideo *)video)->state; }
extern "C" long long RoomfireVideo_Length(void *video) { return ((__bridge RFVideo *)video)->length; }
extern "C" long long RoomfireVideo_Time(void *video) { return ((__bridge RFVideo *)video)->time; }
extern "C" int RoomfireVideo_Width(void *video) { return ((__bridge RFVideo *)video)->width; }
extern "C" int RoomfireVideo_Height(void *video) { return ((__bridge RFVideo *)video)->height; }
// Good until the next request.
extern "C" const void *RoomfireVideo_Picture(void *video) { return ((__bridge RFVideo *)video)->picture.data(); }

extern "C" void RoomfireVideo_Close(void *video)
{
    RFVideo *v = CFBridgingRelease(video); // what it is doing keeps it until that is done
    v->closed = true;
}
