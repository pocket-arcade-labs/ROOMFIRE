// ROOMFIRE haptics: Core Haptics transient events, falling back to UIImpactFeedbackGenerator.
#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <CoreHaptics/CoreHaptics.h>

static CHHapticEngine *sEngine = nil;
static UIImpactFeedbackGenerator *sFallback = nil;
static BOOL sSupported = NO;

static void StartEngine(void) {
    NSError *err = nil;
    sEngine = [[CHHapticEngine alloc] initAndReturnError:&err];
    if (err || !sEngine) { sSupported = NO; return; }
    sEngine.playsHapticsOnly = YES;
    sEngine.isAutoShutdownEnabled = NO;
    __weak CHHapticEngine *weakEngine = sEngine;
    sEngine.resetHandler = ^{ [weakEngine startAndReturnError:nil]; };
    sEngine.stoppedHandler = ^(CHHapticEngineStoppedReason reason) { (void)reason; };
    [sEngine startAndReturnError:&err];
    sSupported = (err == nil);
}

extern "C" {

void RoomfireHaptics_Prepare(void) {
    if (@available(iOS 13.0, *)) {
        sSupported = CHHapticEngine.capabilitiesForHardware.supportsHaptics;
        if (sSupported) StartEngine();
    }
    if (!sSupported) {
        sFallback = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleMedium];
        [sFallback prepare];
    }
}

void RoomfireHaptics_Transient(float intensity, float sharpness) {
    if (sSupported && sEngine) {
        CHHapticEventParameter *i = [[CHHapticEventParameter alloc] initWithParameterID:CHHapticEventParameterIDHapticIntensity value:intensity];
        CHHapticEventParameter *s = [[CHHapticEventParameter alloc] initWithParameterID:CHHapticEventParameterIDHapticSharpness value:sharpness];
        CHHapticEvent *ev = [[CHHapticEvent alloc] initWithEventType:CHHapticEventTypeHapticTransient parameters:@[i, s] relativeTime:0];
        NSError *err = nil;
        CHHapticPattern *pattern = [[CHHapticPattern alloc] initWithEvents:@[ev] parameters:@[] error:&err];
        if (err) return;
        id<CHHapticPatternPlayer> player = [sEngine createPlayerWithPattern:pattern error:&err];
        if (err) return;
        [player startAtTime:CHHapticTimeImmediate error:nil];
    } else if (sFallback) {
        [sFallback impactOccurredWithIntensity:intensity];
        [sFallback prepare];
    }
}

}
