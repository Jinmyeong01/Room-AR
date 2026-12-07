#import <SafariServices/SafariServices.h>
#import <UIKit/UIKit.h>
#import <UnityFramework/UnityFramework.h>

static int PresentBuyerReview(NSURL *url) {
    UIViewController *host = UnityGetGLView().window.rootViewController;
    if (!host.view.window || host.presentedViewController) return 0;

    // The system handles photo selection, Quick Look and the Done dismissal.
    SFSafariViewController *review = [[SFSafariViewController alloc] initWithURL:url];
    review.dismissButtonStyle = SFSafariViewControllerDismissButtonStyleDone;
    review.preferredControlTintColor = [UIColor colorWithRed:0.10 green:0.35 blue:0.27 alpha:1.0];
    review.modalPresentationStyle = UIModalPresentationFullScreen;
    [host presentViewController:review animated:YES completion:nil];
    return 1;
}

extern "C" int RoomAROpenBuyerReview(const char *rawURL) {
    if (!rawURL) return 0;
    NSURL *url = [NSURL URLWithString:[NSString stringWithUTF8String:rawURL]];
    if (!url.host.length || !([url.scheme isEqualToString:@"https"] || [url.scheme isEqualToString:@"http"])) return 0;
    if ([NSThread isMainThread]) return PresentBuyerReview(url);
    __block int opened = 0;
    dispatch_sync(dispatch_get_main_queue(), ^{ opened = PresentBuyerReview(url); });
    return opened;
}
