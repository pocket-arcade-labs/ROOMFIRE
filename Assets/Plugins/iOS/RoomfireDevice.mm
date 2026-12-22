// ROOMFIRE device status: heat for the telemetry log (ArTelemetry, DeviceThermal), and the player's own
// settings the menu starts from (RfTheme.FromOs). Called on the main thread.
#import <UIKit/UIKit.h>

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

}
