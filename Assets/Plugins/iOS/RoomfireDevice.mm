// ROOMFIRE device status for the telemetry log (ArTelemetry, DeviceThermal).
#import <Foundation/Foundation.h>

extern "C" {

// NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical; -1 before iOS 11.
int RoomfireDevice_ThermalState(void) {
    if (@available(iOS 11.0, *)) {
        return (int)[[NSProcessInfo processInfo] thermalState];
    }
    return -1;
}

}
