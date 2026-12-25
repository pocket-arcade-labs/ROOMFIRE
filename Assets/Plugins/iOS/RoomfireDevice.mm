// ROOMFIRE device status: heat for the telemetry log (ArTelemetry, DeviceThermal), the player's own settings the menu
// starts from (RfTheme.FromOs), and where the sound goes while the microphone is on (MicTap). Called on the main thread.
// At the end: what an iPhone does when it comes back to the room after a call.
#import <AVFoundation/AVFoundation.h>
#import <UIKit/UIKit.h>
#import <objc/runtime.h>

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
