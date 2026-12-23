// ROOMFIRE share helpers (iOS): system share sheet and Save to Photos.
#import <UIKit/UIKit.h>
#import <Photos/Photos.h>
#include <atomic>

extern UIViewController *UnityGetGLViewController(void);

// What became of the last save (Roomfire.Recording.SaveState). The share sheet and the apps report their own faults.
enum { kSaveWorking = 1, kSaveDone = 2, kSaveNotAllowed = 3, kSaveFailed = 4 };
static std::atomic<int> sSaveState(0);

extern "C" int RoomfireShare_SaveState(void) { return sSaveState; }

extern "C" void RoomfireShare_Present(const char *path)
{
    sSaveState = kSaveDone;
    NSURL *url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *root = UnityGetGLViewController();
        UIActivityViewController *sheet = [[UIActivityViewController alloc] initWithActivityItems:@[url]
                                                                            applicationActivities:nil];
        // iPad needs an anchor for the popover.
        sheet.popoverPresentationController.sourceView = root.view;
        sheet.popoverPresentationController.sourceRect = CGRectMake(CGRectGetMidX(root.view.bounds),
                                                                    CGRectGetMaxY(root.view.bounds), 1, 1);
        [root presentViewController:sheet animated:YES completion:nil];
    });
}

extern "C" void RoomfireShare_SaveToPhotos(const char *path)
{
    sSaveState = kSaveWorking;
    NSURL *url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    void (^save)(void) = ^{
        [[PHPhotoLibrary sharedPhotoLibrary] performChanges:^{
            [PHAssetChangeRequest creationRequestForAssetFromVideoAtFileURL:url];
        } completionHandler:^(BOOL success, NSError *error) {
            if (!success) NSLog(@"[ROOMFIRE] save to Photos failed: %@", error);
            sSaveState = success ? kSaveDone : kSaveFailed;
        }];
    };
    if (@available(iOS 14, *))
    {
        [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:^(PHAuthorizationStatus s) {
            if (s == PHAuthorizationStatusAuthorized || s == PHAuthorizationStatusLimited) save();
            else sSaveState = kSaveNotAllowed;
        }];
    }
    else
    {
        [PHPhotoLibrary requestAuthorization:^(PHAuthorizationStatus s) {
            if (s == PHAuthorizationStatusAuthorized) save();
            else sSaveState = kSaveNotAllowed;
        }];
    }
}

// ---- Direct share targets (spec §11.1).
static BOOL CanOpen(NSString *scheme)
{
    return [[UIApplication sharedApplication] canOpenURL:[NSURL URLWithString:[scheme stringByAppendingString:@"://"]]];
}

extern "C" int RoomfireShare_IsAvailable(const char *target)
{
    NSString *t = [NSString stringWithUTF8String:target];
    __block BOOL ok = NO;
    void (^check)(void) = ^{
        if ([t isEqualToString:@"tiktok"]) ok = CanOpen(@"tiktok") || CanOpen(@"snssdk1233");
        else if ([t isEqualToString:@"instagram_reels"]) ok = CanOpen(@"instagram");
        else if ([t isEqualToString:@"instagram_stories"]) ok = CanOpen(@"instagram-stories");
        else if ([t isEqualToString:@"whatsapp"]) ok = CanOpen(@"whatsapp");
    };
    if ([NSThread isMainThread]) check(); else dispatch_sync(dispatch_get_main_queue(), check);
    return ok ? 1 : 0;
}

static void OpenURL(NSString *s)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        [[UIApplication sharedApplication] openURL:[NSURL URLWithString:s] options:@{} completionHandler:nil];
    });
}

extern "C" void RoomfireShare_To(const char *path, const char *target, const char *metaAppId)
{
    NSString *t = [NSString stringWithUTF8String:target];
    NSString *p = [NSString stringWithUTF8String:path];
    NSString *appId = metaAppId ? [NSString stringWithUTF8String:metaAppId] : @"";
    sSaveState = kSaveDone;

    if ([t isEqualToString:@"instagram_stories"] && appId.length > 0)
    {
        // Instagram's documented Stories flow: background video on the pasteboard, then the URL scheme.
        NSData *video = [NSData dataWithContentsOfFile:p];
        if (video)
        {
            NSDictionary *item = @{ @"com.instagram.sharedSticker.backgroundVideo": video };
            [[UIPasteboard generalPasteboard] setItems:@[item]
                                               options:@{ UIPasteboardOptionExpirationDate: [NSDate dateWithTimeIntervalSinceNow:300] }];
            OpenURL([NSString stringWithFormat:@"instagram-stories://share?source_application=%@", appId]);
            return;
        }
    }
    if ([t isEqualToString:@"instagram_reels"])
    {
        // Save to Photos (add-only), then open Instagram's composer on that asset.
        NSURL *url = [NSURL fileURLWithPath:p];
        void (^save)(void) = ^{
            __block NSString *localId = nil;
            [[PHPhotoLibrary sharedPhotoLibrary] performChanges:^{
                PHAssetChangeRequest *req = [PHAssetChangeRequest creationRequestForAssetFromVideoAtFileURL:url];
                localId = req.placeholderForCreatedAsset.localIdentifier;
            } completionHandler:^(BOOL success, NSError *error) {
                if (success && localId)
                    OpenURL([NSString stringWithFormat:@"instagram://library?LocalIdentifier=%@",
                             [localId stringByAddingPercentEncodingWithAllowedCharacters:NSCharacterSet.URLQueryAllowedCharacterSet]]);
                else
                    RoomfireShare_Present([p UTF8String]);
            }];
        };
        [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:^(PHAuthorizationStatus s) {
            if (s == PHAuthorizationStatusAuthorized || s == PHAuthorizationStatusLimited) save();
            else RoomfireShare_Present([p UTF8String]); // the share sheet needs no access to Photos
        }];
        return;
    }
    // TikTok (until the Share Kit SDK is added), WhatsApp and anything else: the system share sheet,
    // where those apps appear as targets when installed.
    RoomfireShare_Present([p UTF8String]);
}
