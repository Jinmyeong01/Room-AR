#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#import <UnityFramework/UnityFramework.h>

@interface RAPlanPicker : NSObject <UIDocumentPickerDelegate>
@property(nonatomic, copy) NSString *receiver, *directory, *token;
@property(nonatomic, strong) UIDocumentPickerViewController *picker;
- (void)finish:(NSString *)value;
@end

static RAPlanPicker *activePlanPicker;

@implementation RAPlanPicker
- (void)finish:(NSString *)value {
    NSString *reply = [NSString stringWithFormat:@"%@|%@", self.token, value];
    UnitySendMessage(self.receiver.UTF8String, "ReceivePlanSelection", reply.UTF8String);
    self.picker.delegate = nil;
    self.picker = nil;
    activePlanPicker = nil;
}
- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller {
    [self finish:@"cancel"];
}
- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls {
    NSURL *url = urls.firstObject;
    if (!url) { [self finish:@"cancel"]; return; }
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        BOOL scoped = [url startAccessingSecurityScopedResource];
        NSNumber *size = nil;
        [url getResourceValue:&size forKey:NSURLFileSizeKey error:nullptr];
        NSString *result = @"error";
        if (size && size.unsignedLongLongValue > 0 && size.unsignedLongLongValue <= 8 * 1024 * 1024) {
            NSString *name = [url.pathExtension.lowercaseString isEqualToString:@"png"] ? @"plan.png" : @"plan.jpg";
            NSURL *destination = [NSURL fileURLWithPath:[self.directory stringByAppendingPathComponent:name]];
            if ([[NSFileManager defaultManager] copyItemAtURL:url toURL:destination error:nullptr]) result = name;
        }
        if (scoped) [url stopAccessingSecurityScopedResource];
        dispatch_async(dispatch_get_main_queue(), ^{ [self finish:result]; });
    });
}
@end

extern "C" void RoomARPickPlan(const char *receiver, const char *directory, const char *token) {
    NSString *name = [NSString stringWithUTF8String:receiver];
    NSString *folder = [NSString stringWithUTF8String:directory];
    NSString *identifier = [NSString stringWithUTF8String:token];
    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *host = UnityGetGLView().window.rootViewController;
        if (activePlanPicker || !host.view.window || host.presentedViewController) {
            UnitySendMessage(name.UTF8String, "ReceivePlanSelection", [[identifier stringByAppendingString:@"|error"] UTF8String]);
            return;
        }
        activePlanPicker = [RAPlanPicker new];
        activePlanPicker.receiver = name;
        activePlanPicker.directory = folder;
        activePlanPicker.token = identifier;
        activePlanPicker.picker = [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:@[UTTypePNG, UTTypeJPEG] asCopy:YES];
        activePlanPicker.picker.delegate = activePlanPicker;
        activePlanPicker.picker.modalPresentationStyle = UIModalPresentationFullScreen;
        [host presentViewController:activePlanPicker.picker animated:YES completion:nil];
    });
}
