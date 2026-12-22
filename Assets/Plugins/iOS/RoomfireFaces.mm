// Finds faces in pictures of a video that is about to be shared, when the player asked to blur them (spec 8).
// Detection only, on the phone: where a face is, never whose. One picture at a time.
#import <CoreGraphics/CoreGraphics.h>
#import <Foundation/Foundation.h>
#import <Vision/Vision.h>
#include <algorithm>
#include <atomic>
#include <cstring>
#include <vector>

static const int kWorking = -1, kFailed = -2;
static std::atomic<int> gState{0}; // kWorking, kFailed, or how many faces gBoxes holds
static std::vector<float> gBoxes;  // written before gState leaves kWorking, read after

// Starts on a picture (RGBA, top row first), which is copied. 0 while the last one is not done.
extern "C" int RoomfireFaces_Start(const void *rgba, int width, int height)
{
    if (gState.load() == kWorking) return 0;
    gState.store(kWorking);
    NSData *data = [NSData dataWithBytes:rgba length:(NSUInteger)width * (NSUInteger)height * 4];
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        @autoreleasepool {
            CGColorSpaceRef space = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
            CGDataProviderRef provider = CGDataProviderCreateWithCFData((__bridge CFDataRef)data);
            CGBitmapInfo layout = (CGBitmapInfo)((uint32_t)kCGImageAlphaNoneSkipLast | (uint32_t)kCGBitmapByteOrder32Big);
            CGImageRef image = CGImageCreate(width, height, 8, 32, (size_t)width * 4, space, layout, provider, NULL, false,
                                             kCGRenderingIntentDefault);
            VNDetectFaceRectanglesRequest *request = [[VNDetectFaceRectanglesRequest alloc] init];
            NSError *error = nil;
            BOOL ok = NO;
            if (image != NULL)
            {
                VNImageRequestHandler *handler = [[VNImageRequestHandler alloc] initWithCGImage:image options:@{}];
                ok = [handler performRequests:@[ request ] error:&error];
            }
            gBoxes.clear();
            if (ok)
            {
                for (VNFaceObservation *face in request.results)
                {
                    CGRect r = face.boundingBox; // fractions, from the bottom left corner
                    gBoxes.push_back((float)r.origin.x);
                    gBoxes.push_back((float)(1.0 - r.origin.y - r.size.height));
                    gBoxes.push_back((float)r.size.width);
                    gBoxes.push_back((float)r.size.height);
                }
            }
            else NSLog(@"[ROOMFIRE] face detection failed: %@", error);
            CGImageRelease(image);
            CGDataProviderRelease(provider);
            CGColorSpaceRelease(space);
            gState.store(ok ? (int)(gBoxes.size() / 4) : kFailed);
        }
    });
    return 1;
}

// -1 while it works, -2 if it failed, otherwise how many faces it wrote to out: x, y, width and height of
// each, as fractions of the picture from its top left corner.
extern "C" int RoomfireFaces_Poll(float *out, int max)
{
    int n = gState.load();
    if (n <= 0) return n;
    n = std::min(n, max);
    std::memcpy(out, gBoxes.data(), (size_t)n * 4 * sizeof(float));
    return n;
}
