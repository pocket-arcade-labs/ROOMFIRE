// ROOMFIRE device status: heat for the telemetry log (ArTelemetry, DeviceThermal), the player's own settings the menu
// starts from (RfTheme.FromOs), where the sound goes while the microphone is on (MicTap), and how much storage is free
// (PhoneStorage). Called on the main thread. At the end: what an iPhone does when it comes back to the room after a call.
#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>
#import <objc/runtime.h>
#include <atomic>

extern "C" {

// NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical; -1 before iOS 11.
int RoomfireDevice_ThermalState(void) {
    if (@available(iOS 11.0, *)) {
        return (int)[[NSProcessInfo processInfo] thermalState];
    }
    return -1;
}

// 1 while Reduce Motion is on in the phone's accessibility settings.
int RoomfireDevice_ReduceMotion(void) {
    return UIAccessibilityIsReduceMotionEnabled() ? 1 : 0;
}

// The text size chosen in the phone's settings, by its UIContentSizeCategory name; the caller frees it.
char *RoomfireDevice_TextSize(void) {
    return strdup([[UIApplication sharedApplication].preferredContentSizeCategory UTF8String]);
}

// With its microphone on an iPhone plays as in a call: through the small speaker at the ear, and without the buzzer. The
// match goes on through the loudspeaker, or through earbuds in full quality with the phone's own microphone.
void RoomfireDevice_LoudWhileListening(void) {
    AVAudioSession *session = [AVAudioSession sharedInstance];
    if (![session.category isEqualToString:AVAudioSessionCategoryPlayAndRecord]) return;
    AVAudioSessionCategoryOptions loud = (session.categoryOptions & AVAudioSessionCategoryOptionMixWithOthers)
        | AVAudioSessionCategoryOptionDefaultToSpeaker | AVAudioSessionCategoryOptionAllowBluetoothA2DP;
    NSError *error = nil;
    if (session.categoryOptions != loud
        && ![session setCategory:AVAudioSessionCategoryPlayAndRecord mode:session.mode options:loud error:&error]) {
        NSLog(@"[ROOMFIRE] The sound stays at the ear: %@", error);
    }
    [session setAllowHapticsAndSystemSoundsDuringRecording:YES error:nil];
}

// Free storage in bytes, with what the phone clears by itself for a video somebody asked for; -1 before it is known. The
// phone takes its time to count that, so it is done beside the game: this says what the last count found and starts another.
long long RoomfireDevice_FreeBytes(void) {
    static std::atomic<long long> found(-1);
    static std::atomic<bool> counting(false);
    if (!counting.exchange(true)) {
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
            @autoreleasepool {
                NSURL *folder = [NSURL fileURLWithPath:NSTemporaryDirectory() isDirectory:YES];
                NSDictionary<NSURLResourceKey, id> *space = [folder resourceValuesForKeys:
                    @[NSURLVolumeAvailableCapacityForImportantUsageKey, NSURLVolumeAvailableCapacityKey] error:nil];
                long long cleared = [space[NSURLVolumeAvailableCapacityForImportantUsageKey] longLongValue];
                long long now = [space[NSURLVolumeAvailableCapacityKey] longLongValue];
                found = space ? (cleared > now ? cleared : now) : -1;
                counting = false;
            }
        });
    }
    return found;
}

}

// After a call or another app ARKit asks its delegate whether to look for the room it knew. AR Foundation's delegate has
// no answer to that, and then ARKit gives up by itself after some seconds and counts from wherever the phone is by then:
// the friends in a match would stand beside the real room, and nobody would know. With this answer it goes on looking
// and says so, and ArRig.GiveUpOldRoom ends that when it is time. If the class ever has an answer of its own, that stays.
static BOOL RoomfireLookForTheRoom(id self, SEL _cmd, id session) {
    return YES;
}

@interface RoomfireRoom : NSObject
@end

@implementation RoomfireRoom
+ (void)load {
    Class delegate = objc_getClass("SessionProvider");
    if (delegate) {
        class_addMethod(delegate, sel_registerName("sessionShouldAttemptRelocalization:"), (IMP)RoomfireLookForTheRoom, "B@:@");
    }
}
@end
