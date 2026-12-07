#import <AppKit/AppKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#import <WebKit/WebKit.h>

@interface RoomBuyerReviewSheet : NSObject <NSWindowDelegate, WKUIDelegate, WKNavigationDelegate>
@property(nonatomic, strong) NSURL *page;
@property(nonatomic, strong) NSWindow *window;
@property(nonatomic, weak) NSWindow *parent;
@property(nonatomic, strong) WKWebView *web;
@property(nonatomic, strong) NSButton *retry;
@property(nonatomic, strong) NSTextField *status;
@property(nonatomic, strong) NSOpenPanel *picker;
@end

static RoomBuyerReviewSheet *activeReview;

@implementation RoomBuyerReviewSheet

- (void)showPage {
    self.status.stringValue = @"";
    self.retry.hidden = YES;
    [self.web loadRequest:[NSURLRequest requestWithURL:self.page]];
}

- (void)presentOn:(NSWindow *)parent {
    self.parent = parent;
    NSScreen *screen = parent.screen ?: NSScreen.mainScreen;
    CGFloat width = MAX(360, MIN(680, CGRectGetWidth(parent.frame) - 8));
    CGFloat height = MAX(420, MIN(830, CGRectGetHeight(screen.visibleFrame) - 120));
    self.window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, width, height)
                                             styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskResizable
                                               backing:NSBackingStoreBuffered defer:NO];
    self.window.title = @"사진으로 가구 만들기";
    self.window.releasedWhenClosed = NO;
    self.window.minSize = NSMakeSize(340, 380);
    self.window.delegate = self;

    NSView *content = self.window.contentView;
    self.web = [[WKWebView alloc] initWithFrame:NSZeroRect configuration:[WKWebViewConfiguration new]];
    self.web.navigationDelegate = self;
    self.web.UIDelegate = self;
    self.web.translatesAutoresizingMaskIntoConstraints = NO;
    self.status = [NSTextField labelWithString:@""];
    self.status.lineBreakMode = NSLineBreakByTruncatingTail;
    self.status.textColor = NSColor.secondaryLabelColor;
    self.retry = [NSButton buttonWithTitle:@"다시 연결" target:self action:@selector(showPage)];
    NSButton *done = [NSButton buttonWithTitle:@"닫기" target:self action:@selector(finish:)];
    done.keyEquivalent = @"\e";
    NSStackView *bar = [NSStackView stackViewWithViews:@[self.status, self.retry, done]];
    bar.alignment = NSLayoutAttributeCenterY;
    bar.distribution = NSStackViewDistributionFill;
    bar.spacing = 8;
    [self.status setContentHuggingPriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    bar.translatesAutoresizingMaskIntoConstraints = NO;
    [content addSubview:bar];
    [content addSubview:self.web];
    [NSLayoutConstraint activateConstraints:@[
        [bar.leadingAnchor constraintEqualToAnchor:content.leadingAnchor constant:14],
        [bar.trailingAnchor constraintEqualToAnchor:content.trailingAnchor constant:-14],
        [bar.topAnchor constraintEqualToAnchor:content.topAnchor constant:8],
        [self.web.topAnchor constraintEqualToAnchor:bar.bottomAnchor constant:8],
        [self.web.leadingAnchor constraintEqualToAnchor:content.leadingAnchor],
        [self.web.trailingAnchor constraintEqualToAnchor:content.trailingAnchor],
        [self.web.bottomAnchor constraintEqualToAnchor:content.bottomAnchor]
    ]];
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(finish:)
                                                  name:NSWindowWillCloseNotification object:parent];
    [parent beginSheet:self.window completionHandler:^(__unused NSModalResponse result) {
        [[NSNotificationCenter defaultCenter] removeObserver:self];
        [self.picker cancel:nil];
        self.web.navigationDelegate = nil;
        self.web.UIDelegate = nil;
        [self.web stopLoading];
        [self.window orderOut:nil];
        if (activeReview == self) activeReview = nil;
    }];
    [self showPage];
}

- (void)finish:(id)sender {
    [self.picker cancel:nil];
    if (self.window.sheetParent) [self.window.sheetParent endSheet:self.window];
}

- (BOOL)windowShouldClose:(NSWindow *)window {
    [self finish:nil];
    return NO;
}

- (void)webView:(WKWebView *)web runOpenPanelWithParameters:(WKOpenPanelParameters *)parameters
        initiatedByFrame:(WKFrameInfo *)frame completionHandler:(void (^)(NSArray<NSURL *> *))completion {
    if (!frame.mainFrame || self.picker || !self.window.sheetParent) {completion(nil); return;}
    NSOpenPanel *picker = NSOpenPanel.openPanel;
    self.picker = picker;
    picker.title = @"3D로 만들 가구 사진 선택";
    picker.canChooseDirectories = NO;
    picker.canChooseFiles = YES;
    picker.allowsMultipleSelection = NO;
    NSArray<UTType *> *photoTypes = @[UTTypeJPEG, UTTypePNG, UTTypeWebP];
    UTType *avif = [UTType typeWithFilenameExtension:@"avif" conformingToType:UTTypeImage];
    picker.allowedContentTypes = avif ? [photoTypes arrayByAddingObject:avif] : photoTypes;
    [picker beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        self.picker = nil;
        completion(result == NSModalResponseOK ? picker.URLs : nil);
    }];
}

- (void)webView:(WKWebView *)web decidePolicyForNavigationAction:(WKNavigationAction *)action
        decisionHandler:(void (^)(WKNavigationActionPolicy))decision {
    NSURL *target = action.request.URL;
    BOOL samePage = [target.scheme isEqualToString:self.page.scheme] && [target.host isEqualToString:self.page.host]
            && (target.port == self.page.port || [target.port isEqual:self.page.port])
            && [target.path isEqualToString:self.page.path];
    decision(action.targetFrame.mainFrame && samePage ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
}

- (void)showLoadError:(NSError *)error {
    if (error.code == NSURLErrorCancelled && [error.domain isEqualToString:NSURLErrorDomain]) return;
    self.status.stringValue = @"가구 서버에 연결하지 못했습니다.";
    self.retry.hidden = NO;
}
- (void)webView:(WKWebView *)web didFailProvisionalNavigation:(WKNavigation *)navigation withError:(NSError *)error {
    [self showLoadError:error];
}
- (void)webView:(WKWebView *)web didFailNavigation:(WKNavigation *)navigation withError:(NSError *)error {
    [self showLoadError:error];
}
- (void)webViewWebContentProcessDidTerminate:(WKWebView *)web {
    self.status.stringValue = @"검토 화면을 다시 열어 주세요.";
    self.retry.hidden = NO;
}
@end

static int OpenOnMainThread(NSURL *page) {
    if (activeReview) return 1;
    NSWindow *parent = NSApp.mainWindow ?: NSApp.keyWindow;
    if (!parent || !parent.visible || parent.attachedSheet) return 0;
    activeReview = [RoomBuyerReviewSheet new];
    activeReview.page = page;
    [activeReview presentOn:parent];
    return 1;
}

__attribute__((visibility("default"))) int RoomAROpenBuyerReviewMac(const char *rawURL) {
    if (!rawURL) return 0;
    @autoreleasepool {
        NSURL *page = [NSURL URLWithString:[NSString stringWithUTF8String:rawURL]];
        if (!page.host.length || ![page.path isEqualToString:@"/buyer/photo"] ||
                !([page.scheme isEqualToString:@"https"] || [page.scheme isEqualToString:@"http"])) return 0;
        if (NSThread.isMainThread) return OpenOnMainThread(page);
        __block int opened = 0;
        dispatch_sync(dispatch_get_main_queue(), ^{ opened = OpenOnMainThread(page); });
        return opened;
    }
}
