// ROOMFIRE share helpers (iOS): system share sheet and Save to Photos.
#import <UIKit/UIKit.h>
#import <Photos/Photos.h>

extern UIViewController *UnityGetGLViewController(void);

extern "C" void RoomfireShare_Present(const char *path)
{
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
    NSURL *url = [NSURL fileURLWithPath:[NSString stringWithUTF8String:path]];
    void (^save)(void) = ^{
        [[PHPhotoLibrary sharedPhotoLibrary] performChanges:^{
            [PHAssetChangeRequest creationRequestForAssetFromVideoAtFileURL:url];
        } completionHandler:^(BOOL success, NSError *error) {
            if (!success) NSLog(@"[ROOMFIRE] save to Photos failed: %@", error);
        }];
    };
    if (@available(iOS 14, *))
    {
        [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:^(PHAuthorizationStatus s) {
            if (s == PHAuthorizationStatusAuthorized || s == PHAuthorizationStatusLimited) save();
        }];
    }
    else
    {
        [PHPhotoLibrary requestAuthorization:^(PHAuthorizationStatus s) {
            if (s == PHAuthorizationStatusAuthorized) save();
        }];
    }
}
