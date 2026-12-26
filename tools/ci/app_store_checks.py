#!/usr/bin/env python3
"""What the App Store checks in an iPhone build of ROOMFIRE, checked here first (run in appstore.yml, on a Mac).

Apple looks at a build only once it was sent, and tells what is wrong by mail. Checked in the archive before that:

  1. It holds one app and nothing else: of any other archive Xcode sends nothing.
  2. The app is made with the tools for iOS 26 or later, for iPhones only, under the number of the run that built it
     (Apple takes each number once), and has its icon without see-through places, a launch screen and the answer about
     encryption, which Apple would else ask for at each build.
  3. Nothing is in it that Apple refuses: a folder Frameworks inside a framework (even an empty one), Swift's own
     libraries, scripts, code for other processors, bitcode.
  4. Everything of the phone's that its code can ask for has a text that says why, and there are no other texts than
     those the store forms explain (docs/store/forms.md).
  5. Each kind of call that Apple wants a reason for has one in a privacy manifest beside it.
  6. It starts on the oldest iOS it is made for: what came with a later one is not demanded.
  7. ARKit is in it, and in a store build none of the switches of test builds (StartedWith.cs).

Usage: app_store_checks.py <folder>.xcarchive <build number> [store]. Exit code 1 on any failure.
"""
import glob
import json
import os
import plistlib
import re
import struct
import subprocess
import sys

SDK = 26
TEXTS = {
    "NSCameraUsageDescription": ("AVCaptureDevice", "ARSession"),
    "NSMicrophoneUsageDescription": ("AVAudioRecorder", "AVAudioEngine"),
    "NSLocalNetworkUsageDescription": (),
    "NSPhotoLibraryAddUsageDescription": ("PHPhotoLibrary", "PHAssetChangeRequest"),
}
NO_TEXTS = {  # the game asks for none of these
    "NSPhotoLibraryUsageDescription": ("PHAsset", "UIImagePickerController"),
    "NSMotionUsageDescription": ("CMPedometer", "CMMotionActivityManager", "CMSensorRecorder", "CMAltimeter", "CMHeadphoneMotionManager"),
    "NSLocationWhenInUseUsageDescription": ("CLLocationManager",),
    "NSBluetoothAlwaysUsageDescription": ("CBCentralManager", "CBPeripheralManager", "CBManager"),
    "NSUserTrackingUsageDescription": ("ATTrackingManager", "ASIdentifierManager"),
    "NSAppleMusicUsageDescription": ("MPMediaLibrary", "MPMediaQuery"),
    "NSSpeechRecognitionUsageDescription": ("SFSpeechRecognizer",),
    "NSFaceIDUsageDescription": ("LAContext",),
    "NSContactsUsageDescription": ("CNContactStore",),
    "NSCalendarsFullAccessUsageDescription": ("EKEventStore",),
    "NSNearbyInteractionUsageDescription": ("NISession",),
}
# Calls that want a reason (developer.apple.com/documentation/bundleresources/describing-use-of-required-reason-api).
REASONS = {
    "UserDefaults": {"_OBJC_CLASS_$_NSUserDefaults"},
    "FileTimestamp": {"_stat", "_fstat", "_lstat", "_fstatat", "_NSFileModificationDate", "_NSFileCreationDate",
                      "_NSURLContentModificationDateKey", "_NSURLCreationDateKey"},
    "DiskSpace": {"_statfs", "_fstatfs", "_statvfs", "_fstatvfs", "_NSFileSystemFreeSize", "_NSFileSystemSize",
                  "_NSURLVolumeAvailableCapacityKey", "_NSURLVolumeAvailableCapacityForImportantUsageKey"},
    "SystemBootTime": {"_mach_absolute_time"},
    "ActiveKeyboards": set(),
}
METHODS = {"SystemBootTime": b"\0systemUptime\0", "ActiveKeyboards": b"\0activeInputModes\0"}
LATER = {"RoomPlan", "libswift_StringProcessing.dylib", "libswift_RegexParser.dylib", "libswiftRegexBuilder.dylib",
         "libswiftObservation.dylib", "libswiftSynchronization.dylib", "libswift_Builtin_float.dylib"}  # than iOS 15
SWITCH = b"ROOMFIRE_WITHOUT_AR"

bad = []


def tool(*words):
    return subprocess.run(words, capture_output=True, text=True, check=True, timeout=120).stdout


def say(ok, what, wrong=None):
    print(f"  {'ok  ' if ok else 'FAIL'} {what}")
    if not ok:
        bad.append(wrong or what)


def plist(path):
    with open(path, "rb") as f:
        return plistlib.load(f)


def names(raw):
    """Out of a file of machine code: the names it takes from elsewhere, and those it has for others. Apple's nm says the
    same, but took six minutes for the engine."""
    magic, count = struct.unpack_from("<I12xI", raw)
    if magic != 0xFEEDFACF:
        sys.exit("::error::the app's code is not of one 64-bit processor alone")
    at, taken, own = 32, set(), set()
    for _ in range(count):
        command, size = struct.unpack_from("<II", raw, at)
        if command == 2:  # LC_SYMTAB
            entries, n, texts = struct.unpack_from("<III", raw, at + 8)
            for name, kind in struct.iter_unpack("<IB11x", raw[entries:entries + 16 * n]):
                if kind & 0xE1 == 1:  # seen from outside, and no note for the debugger
                    (own if kind & 0x0E else taken).add(raw[texts + name:raw.index(b"\0", texts + name)].decode())
        at += size
    return taken, own


def code(app, path, oldest):
    """One file of machine code: what it is made for, what it asks of the phone, what it demands."""
    name = os.path.relpath(path, app)
    print(f"== {name} ({os.path.getsize(path) / 1e6:.0f} MB)")
    kinds = tool("lipo", "-archs", path).split()
    say(kinds == ["arm64"], f"for {' '.join(kinds)}", f"{name} is for {' '.join(kinds)}, not for arm64 alone")
    commands = tool("otool", "-l", path)
    say("__LLVM" not in commands, "no bitcode", f"{name} has bitcode")
    least = re.search(r"\bminos ([\d.]+)", commands)
    say(least and least[1] == oldest, f"for iOS {least and least[1]} and later", f"{name} is not made for iOS {oldest} like the app")
    demanded = re.findall(r"cmd LC_LOAD_DYLIB\n.*\n\s+name (\S+)", commands)
    wished = re.findall(r"cmd LC_LOAD_WEAK_DYLIB\n.*\n\s+name (\S+)", commands)
    late = sorted(LATER & {os.path.basename(d) for d in demanded})
    say(not late, "demands nothing that came after iOS 15; asks for " + (", ".join(sorted(os.path.basename(w) for w in wished)) or "nothing more"),
        f"{name} does not start on iOS {oldest}: it demands {', '.join(late)}")
    with open(path, "rb") as f:
        raw = f.read()
    needs, has = names(raw)
    kinds = sorted(k for k, calls in REASONS.items() if calls & needs or (k in METHODS and METHODS[k] in raw))
    return needs, has, kinds


def check(archive, number, store):
    about = plist(os.path.join(archive, "Info.plist")).get("ApplicationProperties", {})
    made = sorted(os.listdir(os.path.join(archive, "Products"))) + sorted(os.listdir(os.path.join(archive, "Products", "Applications")))
    print(f"== {os.path.basename(archive)}: {about.get('CFBundleIdentifier')} {about.get('CFBundleShortVersionString')} ({about.get('CFBundleVersion')})")
    say(bool(about) and len(made) == 2, "one app: " + ", ".join(made), "the archive is not one of an app alone: " + ", ".join(made))
    app = os.path.join(archive, "Products", "Applications", made[-1])
    info = plist(os.path.join(app, "Info.plist"))
    size = sum(os.path.getsize(os.path.join(d, f)) for d, _, files in os.walk(app) for f in files)
    say(size < 4e9, f"{size / 1e6:.0f} MB")

    sdk = str(info.get("DTPlatformVersion"))
    say(int(sdk.split(".")[0]) >= SDK, f"made with the tools for iOS {sdk} (Xcode {info.get('DTXcode')})", f"made for iOS {sdk}; the App Store takes {SDK} or later")
    say(info.get("UIDeviceFamily") == [1], f"for iPhones only: {info.get('UIDeviceFamily')}")
    version, build = str(info.get("CFBundleShortVersionString")), str(info.get("CFBundleVersion"))
    say(re.fullmatch(r"\d+(\.\d+){1,2}", version) and build == number, f"version {version}, build {build}",
        f"version {version}, build {build}: not build {number}, as its run")
    say(info.get("ITSAppUsesNonExemptEncryption") is False, "says that it has no encryption of its own")
    say("UILaunchStoryboardName" in info or "UILaunchScreen" in info, f"launch screen: {info.get('UILaunchStoryboardName', 'in Info.plist')}", "no launch screen")
    icon = info.get("CFBundleIcons", {}).get("CFBundlePrimaryIcon", {}).get("CFBundleIconName")
    pictures = [p for p in json.loads(tool("xcrun", "assetutil", "--info", os.path.join(app, "Assets.car"))) if p.get("AssetType") == "Icon Image"]
    large = [p for p in pictures if p.get("PixelWidth") == 1024]
    say(icon and large and all(p.get("Opaque") for p in large), f"icon {icon}: {len(pictures)} pictures, of 1024 pixels {len(large)}, all of it solid", "the store's icon of 1024 pixels is missing or see-through")

    inside = [os.path.relpath(os.path.join(d, n), app) for d, folders, files in os.walk(app) for n in folders + files]
    frameworks = sorted(os.listdir(os.path.join(app, "Frameworks")))
    say(frameworks == ["UnityFramework.framework"], "frameworks: " + ", ".join(frameworks), "Frameworks holds " + ", ".join(frameworks))
    stray = [p for p in inside if re.search(r"\.framework/(.*/)?Frameworks$|\.(a|o|h|sh|py|pl|dylib|swiftmodule|xcconfig)$", p)]
    say(not stray, "nothing in it that does not belong there", "Apple refuses " + ", ".join(stray[:5]))

    texts = {k: v for k, v in info.items() if k.endswith("UsageDescription")}
    for key in sorted(texts):
        say(key in TEXTS and len(texts[key]) > 20, f"{key}: {texts[key]}", f"{key} is a text that docs/store/forms.md does not explain")

    oldest = str(info.get("MinimumOSVersion"))
    framework = os.path.join(app, "Frameworks", "UnityFramework.framework")
    for path in (os.path.join(app, info["CFBundleExecutable"]), os.path.join(framework, "UnityFramework")):
        needs, has, kinds = code(app, path, oldest)
        for key, classes in {**TEXTS, **NO_TEXTS}.items():
            uses = sorted(c for c in classes if "_OBJC_CLASS_$_" + c in needs)
            if uses:
                say(key in texts, f"{key.replace('UsageDescription', '')}: {', '.join(uses)}", f"{', '.join(uses)} can ask for something without a {key}")
        manifests = glob.glob(os.path.join(os.path.dirname(path), "PrivacyInfo.xcprivacy"))
        given = {t["NSPrivacyAccessedAPIType"].replace("NSPrivacyAccessedAPICategory", "") for m in manifests for t in plist(m).get("NSPrivacyAccessedAPITypes", [])}
        say(set(kinds) <= given, f"reasons wanted for {', '.join(kinds) or 'nothing'}; given for {', '.join(sorted(given)) or 'nothing'}",
            f"no reason given in a privacy manifest for {', '.join(sorted(set(kinds) - given))}")
    say("_UnityARKit_Session_IsSupported" in has, "ARKit's part of the engine is linked in",
        "libUnityARKit.a was not linked: the camera would never start")

    symbols = sorted(os.listdir(os.path.join(archive, "dSYMs"))) if os.path.isdir(os.path.join(archive, "dSYMs")) else []
    say(len(symbols) == 2, "names for crash reports: " + (", ".join(symbols) or "none"))
    texts = [open(f, "rb").read() for f in glob.glob(os.path.join(app, "Data", "**", "global-metadata.dat"), recursive=True)]
    switches = any(SWITCH in t for t in texts)
    say(texts and switches != store, f"a {'store' if store else 'test'} build, {'with' if switches else 'without'} the switches of test builds",
        "the game's own texts are missing" if not texts else f"a {'store' if store else 'test'} build {'with' if switches else 'without'} the switches of test builds")


def main():
    if len(sys.argv) not in (3, 4) or sys.argv[3:] not in ([], ["store"]):
        sys.exit(__doc__)
    sys.stdout.reconfigure(line_buffering=True)
    check(sys.argv[1].rstrip("/"), sys.argv[2], store=len(sys.argv) == 4)
    for b in bad:
        print(f"::error::{b}")
    print("App Store checks: " + ("FAILED" if bad else "passed"))
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
