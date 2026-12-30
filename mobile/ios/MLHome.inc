// SPDX-License-Identifier: GPL-3.0-or-later
// Included by the iOS scene delegate. The bundled page cannot navigate,
// read device credentials or start a host. Video and input use native UIKit.
#import <WebKit/WebKit.h>
#import <Security/Security.h>
#import <VideoToolbox/VideoToolbox.h>
#import "PairManager.h"
#import "ConnectionHelper.h"
#import "ServerInfoResponse.h"
#import "TemporaryApp.h"
#import "StreamFrameViewController.h"
#import "StreamConfiguration.h"
#import "ControllerSupport.h"
#import "IdManager.h"
#import "libmoonnet.h"

static NSString *const MLLoopback = @"127.0.0.1:47989";
static const unsigned short MLTlsPort = 47984;

static NSData *MLIdentity(void) {
    NSDictionary *key=@{(__bridge id)kSecClass:(__bridge id)kSecClassGenericPassword,
                         (__bridge id)kSecAttrService:[NSBundle mainBundle].bundleIdentifier,
                         (__bridge id)kSecAttrAccount:@"MoonLink.Device.v1"};
    NSMutableDictionary *query=[key mutableCopy];
    query[(__bridge id)kSecReturnData]=@YES;
    CFTypeRef stored=NULL;
    OSStatus rc=SecItemCopyMatching((__bridge CFDictionaryRef)query,&stored);
    if(rc==errSecSuccess){
        NSData *result=CFBridgingRelease(stored);
        return result.length==32?result:nil;
    }
    if(rc!=errSecItemNotFound)return nil;
    NSMutableData *seed=[NSMutableData dataWithLength:32];
    if(SecRandomCopyBytes(kSecRandomDefault,seed.length,seed.mutableBytes)!=errSecSuccess)return nil;
    NSMutableDictionary *item=[key mutableCopy];
    item[(__bridge id)kSecAttrAccessible]=(__bridge id)kSecAttrAccessibleWhenUnlockedThisDeviceOnly;
    item[(__bridge id)kSecValueData]=seed;
    return SecItemAdd((__bridge CFDictionaryRef)item,NULL)==errSecSuccess?seed:nil;
}
static NSString *MLString(id s){return [s isKindOfClass:NSString.class]?s:@"";}
static BOOL MLHex(NSString *key,NSUInteger length) {
    return key.length==length&&[key rangeOfCharacterFromSet:
        [[NSCharacterSet characterSetWithCharactersInString:@"0123456789abcdef"] invertedSet]].location==NSNotFound;
}
static BOOL MLCommand(long long token,NSDictionary *payload) {
    if(!token||![NSJSONSerialization isValidJSONObject:payload])return NO;
    NSData *data=[NSJSONSerialization dataWithJSONObject:payload options:0 error:nil];
    NSString *text=[[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    return text&&MLSend(token,(char *)text.UTF8String);
}
static void MLGeometry(UIViewController *controller,UIInterfaceOrientationMask mask) {
    if(@available(iOS 16,*)){
        [controller setNeedsUpdateOfSupportedInterfaceOrientations];
        [controller.navigationController setNeedsUpdateOfSupportedInterfaceOrientations];
        UIWindowScene *scene=controller.view.window.windowScene;
        if(scene)[scene requestGeometryUpdateWithPreferences:[[UIWindowSceneGeometryPreferencesIOS alloc]
                 initWithInterfaceOrientations:mask] errorHandler:nil];
    }
}
@interface MLNavigation : UINavigationController
@end
@implementation MLNavigation
- (UIInterfaceOrientationMask)supportedInterfaceOrientations {
    return self.topViewController?self.topViewController.supportedInterfaceOrientations:UIInterfaceOrientationMaskAllButUpsideDown;
}
- (UIViewController*)childViewControllerForStatusBarHidden{return self.topViewController;}
- (UIViewController*)childViewControllerForStatusBarStyle{return self.topViewController;}
- (UIViewController*)childViewControllerForHomeIndicatorAutoHidden{return self.topViewController;}
- (UIViewController*)childViewControllerForScreenEdgesDeferringSystemGestures{return self.topViewController;}
@end

@class MLHome;
@interface MLAttempt : NSObject <PairCallback>
@property(nonatomic,weak) MLHome *home;
@property(nonatomic,copy) NSString *peer;
@property(nonatomic,copy) NSString *sid;
@property(nonatomic,copy) NSDictionary *settings;
@property(nonatomic,strong) TemporaryHost *host;
@property(nonatomic,strong) HttpManager *http;
@property(nonatomic,strong) PairManager *pair;
@property(nonatomic,weak) StreamFrameViewController *player;
@property(nonatomic,copy) NSString *route;
@property(nonatomic) BOOL playing;
@property(atomic) BOOL stopped;
@property(nonatomic) long long token;
@end
@interface MLHandler : NSObject<WKScriptMessageHandler>
@property(nonatomic,weak) MLHome *target;
@end
@interface MLHome : UIViewController <WKNavigationDelegate>
@property(nonatomic,strong) WKWebView *web;
@property(nonatomic,strong) NSOperationQueue *work;
@property(nonatomic,strong) NSMutableDictionary<NSString*,NSString*> *ready;
@property(nonatomic,strong) MLAttempt *attempt;
@property(nonatomic,copy) NSString *name;
@property(nonatomic) BOOL loaded;
@property(nonatomic) BOOL asleep;
@property(nonatomic) BOOL dark;
@property(atomic) NSUInteger generation;
@property(atomic) long long token;
- (void)receiveMessage:(NSDictionary*)m;
- (void)emit:(NSDictionary*)e;
- (void)fail:(MLAttempt*)a code:(NSString*)code;
- (void)loadDesktop:(MLAttempt*)a;
- (void)network:(NSDictionary*)e;
@end

@implementation MLHandler
- (void)userContentController:(WKUserContentController*)controller didReceiveScriptMessage:(WKScriptMessage*)msg {
    NSString *body=MLString(msg.body);
    if(!msg.frameInfo.isMainFrame||![msg.name isEqual:@"MoonLink"]||body.length>24576)return;
    NSDictionary *input=[NSJSONSerialization JSONObjectWithData:[body dataUsingEncoding:NSUTF8StringEncoding] options:0 error:nil];
    if([input isKindOfClass:NSDictionary.class])[self.target receiveMessage:input];
}
@end

@implementation MLAttempt
- (void)startPairing:(NSString*)pin {
    if(self.stopped||self.home.attempt!=self||!MLHex(self.sid,32))return;
    [self.home emit:@{@"kind":@"pairing",@"peer":self.peer}];
    if(!MLCommand(self.token,@{@"kind":@"pair",@"sid":self.sid,@"pin":pin?:@""}))
        [self.home fail:self code:@"pairing"];
}
- (void)pairFailed:(NSString*)message {
    if(!self.stopped)[self.home fail:self code:@"pairing"];
}
- (void)alreadyPairedForHost:(TemporaryHost*)host {
    if(!self.stopped)[self.home fail:self code:@"changed"];
}
- (void)pairSuccessful:(NSData*)cert forHost:(TemporaryHost*)host {
    if(self.stopped||self.home.attempt!=self)return;
    if(!cert.length){[self.home fail:self code:@"pairing"];return;}
    self.pair=nil;
    host.serverCert=cert;
    [self.http setServerCert:cert];
    [NSUserDefaults.standardUserDefaults setObject:cert forKey:[@"host." stringByAppendingString:self.peer]];
    [self.home loadDesktop:self];
}
@end

@implementation MLHome
- (UIStatusBarStyle)preferredStatusBarStyle{return self.dark?UIStatusBarStyleLightContent:UIStatusBarStyleDarkContent;}
- (UIInterfaceOrientationMask)supportedInterfaceOrientations{
    return UIDevice.currentDevice.userInterfaceIdiom==UIUserInterfaceIdiomPad?UIInterfaceOrientationMaskAll:UIInterfaceOrientationMaskPortrait;
}
- (void)viewDidLoad {
    [super viewDidLoad];
    self.work=[NSOperationQueue new];self.work.maxConcurrentOperationCount=1;
    self.ready=[NSMutableDictionary dictionary];
    self.name=[NSUserDefaults.standardUserDefaults stringForKey:@"ml.phone.name"]?:UIDevice.currentDevice.model;
    self.view.backgroundColor=UIColor.systemBackgroundColor;
    WKWebViewConfiguration *cfg=[WKWebViewConfiguration new];
    cfg.websiteDataStore=WKWebsiteDataStore.nonPersistentDataStore;
    MLHandler *handler=[MLHandler new];handler.target=self;
    [cfg.userContentController addScriptMessageHandler:handler name:@"MoonLink"];
    self.web=[[WKWebView alloc] initWithFrame:CGRectZero configuration:cfg];
    self.web.navigationDelegate=self;self.web.opaque=NO;
    self.web.scrollView.bounces=NO;
    self.web.scrollView.contentInsetAdjustmentBehavior=UIScrollViewContentInsetAdjustmentNever;
    self.web.allowsLinkPreview=NO;
    self.web.translatesAutoresizingMaskIntoConstraints=NO;
    [self.view addSubview:self.web];
    [NSLayoutConstraint activateConstraints:@[
        [self.web.topAnchor constraintEqualToAnchor:self.view.topAnchor],
        [self.web.bottomAnchor constraintEqualToAnchor:self.view.bottomAnchor],
        [self.web.leadingAnchor constraintEqualToAnchor:self.view.leadingAnchor],
        [self.web.trailingAnchor constraintEqualToAnchor:self.view.trailingAnchor]
    ]];
    NSNotificationCenter *n=NSNotificationCenter.defaultCenter;
    [n addObserver:self selector:@selector(leave:) name:UIApplicationDidEnterBackgroundNotification object:nil];
    [n addObserver:self selector:@selector(wake:) name:UIApplicationDidBecomeActiveNotification object:nil];
    [self loadPage];
}
- (void)loadPage {
    self.loaded=NO;
    NSURL *page=[NSBundle.mainBundle URLForResource:@"moon" withExtension:@"html"];
    if(page)[self.web loadFileURL:page allowingReadAccessToURL:page];
}
- (void)webView:(WKWebView*)webView decidePolicyForNavigationAction:(WKNavigationAction*)action
               decisionHandler:(void (^)(WKNavigationActionPolicy))handler {
    NSURL *local=[NSBundle.mainBundle URLForResource:@"moon" withExtension:@"html"];
    NSURL *url=action.request.URL;
    BOOL allow=action.targetFrame.isMainFrame&&url.isFileURL&&[url.path isEqualToString:local.path];
    handler(allow?WKNavigationActionPolicyAllow:WKNavigationActionPolicyCancel);
}
- (void)webViewWebContentProcessDidTerminate:(WKWebView*)webView{
    if(!self.attempt)[self retire];
    [self loadPage];
}
- (void)viewDidAppear:(BOOL)animated {
    [super viewDidAppear:animated];
    [self.navigationController setNavigationBarHidden:YES animated:NO];
    MLGeometry(self,self.supportedInterfaceOrientations);
}
- (void)emit:(NSDictionary*)e {
    if(!self.loaded||![NSJSONSerialization isValidJSONObject:e])return;
    NSData *body=[NSJSONSerialization dataWithJSONObject:e options:0 error:nil];
    NSString *payload=[[NSString alloc] initWithData:body encoding:NSUTF8StringEncoding];
    if(payload)[self.web evaluateJavaScript:[NSString stringWithFormat:@"window.mobileReceive&&window.mobileReceive(%@)",payload] completionHandler:nil];
}

- (void)retire {
    self.generation++;
    long long handle=self.token;self.token=0;
    if(handle)[self.work addOperationWithBlock:^{MLStop(handle);}];
}
- (void)leave:(NSNotification*)notice {
    self.asleep=YES;
    if(self.attempt){[self endAttempt];[self emit:@{@"kind":@"finished"}];}
    [self retire];
}
- (void)wake:(NSNotification*)notice {
    if(!self.asleep)return;
    self.asleep=NO;if(self.loaded)[self startNetwork];
}
- (void)startNetwork {
    if(self.attempt||self.asleep)return;
    [self retire];
    [self.ready removeAllObjects];
    [self emit:@{@"kind":@"starting"}];
    NSUInteger generation=self.generation;
    NSString *name=[self.name copy];
    __weak MLHome *weakSelf=self;
    [self.work addOperationWithBlock:^{
        @autoreleasepool{
            if(weakSelf.generation!=generation)return;
            NSData *seed=MLIdentity();
            NSString *profile=[NSString stringWithContentsOfURL:[NSBundle.mainBundle URLForResource:@"MoonLink" withExtension:@"network"]
                encoding:NSUTF8StringEncoding error:nil];
            long long handle=seed.length==32&&profile.length>0?MLStart((unsigned char*)seed.bytes,32,(char*)profile.UTF8String,(char*)name.UTF8String):0;
            dispatch_async(dispatch_get_main_queue(),^{
                MLHome *home=weakSelf;
                if(!home||home.generation!=generation){
                    if(handle)dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^{MLStop(handle);});
                    return;
                }
                if(!handle){[home emit:@{@"kind":seed?@"config":@"device"}];return;}
                home.token=handle;
                dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED,0),^{
                    while(weakSelf.token==handle&&weakSelf.generation==generation){
                        @autoreleasepool{
                            char *value=MLNext(handle);
                            if(!value)continue;
                            NSData *data=[NSData dataWithBytes:value length:strlen(value)];
                            MLFree(value);
                            NSDictionary *event=[NSJSONSerialization JSONObjectWithData:data options:0 error:nil];
                            if(![event isKindOfClass:NSDictionary.class])continue;
                            dispatch_async(dispatch_get_main_queue(),^{
                                MLHome *target=weakSelf;
                                if(target&&target.token==handle&&target.generation==generation)[target network:event];
                            });
                        }
                    }
                });
            });
        }
    }];
}
- (void)receiveMessage:(NSDictionary*)m {
    NSString *kind=MLString(m[@"kind"]);
    NSUserDefaults *d=NSUserDefaults.standardUserDefaults;
    if([kind isEqual:@"theme"]){
        self.dark=[m[@"dark"] boolValue];
        self.view.backgroundColor=self.dark?[UIColor colorWithRed:28/255. green:29/255. blue:31/255. alpha:1]:
            [UIColor colorWithRed:244/255. green:246/255. blue:249/255. alpha:1];
        self.web.backgroundColor=self.view.backgroundColor;
        self.web.scrollView.backgroundColor=self.view.backgroundColor;
        [self setNeedsStatusBarAppearanceUpdate];[self.navigationController setNeedsStatusBarAppearanceUpdate];
    }else if([kind isEqual:@"ready"]&&!self.loaded){
        self.loaded=YES;
        NSData *saved=[d dataForKey:@"ml.ui"];
        NSDictionary *prefs=saved?[NSJSONSerialization JSONObjectWithData:saved options:0 error:nil]:nil;
        [self emit:@{@"kind":@"init",@"os":UIDevice.currentDevice.model,@"name":self.name,
                       @"version":[NSBundle.mainBundle objectForInfoDictionaryKey:@"CFBundleShortVersionString"]?:@"0.7.1",
                       @"prefs":prefs?:@{}}];
        [self startNetwork];
    }else if([kind isEqual:@"save"]&&[m[@"prefs"] isKindOfClass:NSDictionary.class]){
        NSData *data=[NSJSONSerialization dataWithJSONObject:m[@"prefs"] options:0 error:nil];
        if(data)[d setObject:data forKey:@"ml.ui"];
    }else if([kind isEqual:@"requestJoin"]){
        MLCommand(self.token,@{@"kind":@"requestJoin"});
    }else if([kind isEqual:@"retry"]){
        [self startNetwork];
    }else if([kind isEqual:@"rename"]&&!self.attempt){
        NSString *name=[MLString(m[@"name"]) stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
        if(name.length&&name.length<=32){
            self.name=name;[d setObject:name forKey:@"ml.phone.name"];[self startNetwork];
        }
    }else if([kind isEqual:@"forget"]&&!self.attempt){
        NSString *peer=MLString(m[@"peer"]);
        if(self.ready[peer])[d removeObjectForKey:[@"host." stringByAppendingString:peer]];
    }else if([kind isEqual:@"stop"]){
        [self endAttempt];
    }else if([kind isEqual:@"connect"]&&!self.attempt){
        NSString *peer=MLString(m[@"peer"]);
        if(!MLHex(peer,64)||!self.token||!self.ready[peer]||![m[@"settings"] isKindOfClass:NSDictionary.class]){
            [self emit:@{@"kind":@"notReady",@"peer":peer}];return;
        }
        MLAttempt *a=[MLAttempt new];
        a.home=self;a.peer=peer;a.sid=@"";a.token=self.token;a.settings=m[@"settings"];
        a.host=[TemporaryHost new];a.host.name=self.ready[peer];a.host.activeAddress=MLLoopback;
        a.host.httpsPort=MLTlsPort;a.host.isNvidiaServerSoftware=NO;
        a.host.serverCert=[d dataForKey:[@"host." stringByAppendingString:peer]];
        self.attempt=a;
        if(!MLCommand(a.token,@{@"kind":@"connect",@"peer":peer,@"known":@(a.host.serverCert.length>0),
                               @"policy":[a.settings[@"path"] isEqual:@"https"]?@"https":@"auto"})){
            [self fail:a code:@"failed"];
        }
    }
}
- (void)endAttempt {
    MLAttempt *a=self.attempt;if(!a)return;
    a.stopped=YES;self.attempt=nil;
    [a.pair cancel];a.pair=nil;
    [a.http cancel];a.http=nil;
    MLCommand(a.token,@{@"kind":@"stop",@"sid":a.sid?:@""});
    if(a.player&&self.navigationController.topViewController==a.player){
        [self.navigationController popToRootViewControllerAnimated:NO];
    }
}
- (void)fail:(MLAttempt*)a code:(NSString*)code {
    if(!a||self.attempt!=a||a.stopped)return;
    [self endAttempt];
    [self emit:@{@"kind":@"error",@"code":code,@"peer":a.peer}];
}
- (void)network:(NSDictionary*)e {
    NSString *kind=MLString(e[@"kind"]);
    if([kind isEqual:@"roster"]){
        [self.ready removeAllObjects];
        if([e[@"peers"] isKindOfClass:NSArray.class]){
            for(NSDictionary *d in e[@"peers"]){
                NSString *peer=MLString(d[@"id"]);
                if(MLHex(peer,64)&&[d[@"online"] boolValue]&&[d[@"ready"] boolValue])self.ready[peer]=MLString(d[@"name"]);
            }
        }
        [self emit:e];return;
    }
    if([@[@"unregistered",@"offline",@"pending",@"rejected",@"duplicate"] containsObject:kind]){
        [self.ready removeAllObjects];if(self.attempt)[self fail:self.attempt code:@"closed"];
        [self emit:e];return;
    }
    if([@[@"identity",@"saveFailed",@"memberLimit"] containsObject:kind]){[self emit:e];return;}
    MLAttempt *a=self.attempt;
    NSString *sid=MLString(e[@"sid"]);
    if(!a||a.stopped||![a.peer isEqual:e[@"peer"]])return;
    if([kind isEqual:@"asking"]&&a.sid.length==0&&MLHex(sid,32))a.sid=sid;
    if(sid.length&&![sid isEqual:a.sid])return;
    if([kind isEqual:@"up"]){
        if(!MLHex(a.sid,32)||![e[@"ip"] isEqual:@"127.0.0.1"]){[self fail:a code:@"failed"];return;}
        a.route=MLString(e[@"route"]);
        [self emit:e];
        if(![e[@"known"] boolValue])a.host.serverCert=nil;
        else if(!a.host.serverCert.length){[self fail:a code:@"changed"];return;}
        [self prepare:a];
    }else if([kind isEqual:@"path"]){
        a.route=MLString(e[@"route"]);
        a.player.streamConfig.moonRoute=a.route;
        a.player.streamConfig.moonRTT=[e[@"rtt"] integerValue];
    }else if([@[@"denied",@"busy",@"notReady",@"closed",@"failed",@"timeout"] containsObject:kind]){
        [self fail:a code:kind];
    }else [self emit:e];
}

- (void)prepare:(MLAttempt*)a {
    BOOL known=a.host.serverCert.length>0;
    if(!known){
        a.http=[[HttpManager alloc] initWithHost:a.host];
    }
    __weak MLHome *weakSelf=self;
    [self.work addOperationWithBlock:^{
        if(a.stopped)return;
        [CryptoManager generateKeyPairUsingSSL];
        [IdManager getUniqueId];
        NSData *cert=[CryptoManager readCertFromFile];
        dispatch_async(dispatch_get_main_queue(),^{
            MLHome *home=weakSelf;
            if(!home||home.attempt!=a||a.stopped)return;
            if(!cert.length){[home fail:a code:@"device"];return;}
            if(known){[home loadDesktop:a];return;}
            PairManager *pair=[[PairManager alloc] initWithManager:a.http host:a.host clientCert:cert callback:a];
            pair.moonSession=a.sid;
            a.pair=pair;
            [home.work addOperation:pair];
        });
    }];
}
- (void)loadDesktop:(MLAttempt*)a {
    HttpManager *http=[[HttpManager alloc] initWithHost:a.host];
    a.http=http;
    __weak MLHome *weakSelf=self;
    [self.work addOperationWithBlock:^{
        if(a.stopped)return;
        ServerInfoResponse *info=[ServerInfoResponse new];
        [http executeRequestSynchronously:[HttpRequest requestForResponse:info withUrlRequest:[http newServerInfoRequest:NO]]];
        if(a.stopped)return;
        if(![info isStatusOk]||![[info getStringTag:TAG_PAIR_STATUS] isEqual:@"1"]){
            dispatch_async(dispatch_get_main_queue(),^{[weakSelf fail:a code:@"changed"];});return;
        }
        [info populateHost:a.host];
        a.host.activeAddress=MLLoopback;
        a.host.httpsPort=MLTlsPort;
        a.host.serverId=nil;
        AppListResponse *apps=[AppListResponse new];
        [http executeRequestSynchronously:[HttpRequest requestForResponse:apps withUrlRequest:[http newAppListRequest]]];
        if(a.stopped)return;
        TemporaryApp *desktop=nil;
        if([apps isStatusOk]){
            for(TemporaryApp *app in [apps getAppList]){
                if(app.id.intValue>0&&app.name.length&&[app.name caseInsensitiveCompare:@"Desktop"]==NSOrderedSame){desktop=app;break;}
            }
        }
        dispatch_async(dispatch_get_main_queue(),^{
            MLHome *home=weakSelf;
            if(!home||home.attempt!=a||a.stopped)return;
            if(!desktop){[home fail:a code:@"desktop"];return;}
            if(a.host.currentGame.intValue>0&&a.host.currentGame.intValue!=desktop.id.intValue){
                [home fail:a code:@"appBusy"];return;
            }
            [home play:a app:desktop];
        });
    }];
}
- (void)play:(MLAttempt*)a app:(TemporaryApp*)desktop {
    StreamConfiguration *config=[StreamConfiguration new];
    config.host=MLLoopback;
    config.httpsPort=MLTlsPort;
    config.appID=desktop.id;
    config.appName=desktop.name;
    config.serverCert=a.host.serverCert;
    config.serverId=nil;
    config.serverCodecModeSupport=a.host.serverCodecModeSupport;
    NSDictionary *o=a.settings;
    BOOL limited=[a.route isEqual:@"https"];
    int h=[o[@"resolution"] intValue],fps=[o[@"fps"] intValue];
    if(h!=720&&h!=1080&&h!=1440&&h!=2160)h=1080;
    if(fps!=30&&fps!=60&&fps!=90&&fps!=120)fps=60;
    config.height=limited?720:h;config.width=config.height*16/9;
    NSInteger displayFPS=self.view.window.windowScene.screen.maximumFramesPerSecond;
    config.frameRate=limited?30:(int)MIN(fps,displayFPS>0?displayFPS:60);
    config.bitRate=(int)lround(MAX(.5,MIN(limited?2.:500.,[o[@"bitrate"] doubleValue]))*1000.);
    config.optimizeGameSettings=NO;
    config.playAudioOnPC=[o[@"hostSound"] boolValue];
    config.audioConfiguration=AUDIO_CONFIGURATION_STEREO;
    config.useFramePacing=YES;
    config.multiController=NO;
    config.gamepadMask=[ControllerSupport getConnectedGamepadMask:config];
    config.supportedVideoFormats=VIDEO_FORMAT_H264;
    if(![o[@"codec"] isEqual:@"h264"]&&VTIsHardwareDecodeSupported(kCMVideoCodecType_HEVC))
        config.supportedVideoFormats|=VIDEO_FORMAT_H265;
    if([o[@"codec"] isEqual:@"av1"]){
        if(@available(iOS 17,*)){
            if(VTIsHardwareDecodeSupported(kCMVideoCodecType_AV1))
                config.supportedVideoFormats|=VIDEO_FORMAT_AV1_MAIN8;
        }
    }
    config.moonTrackpad=[o[@"trackpad"] boolValue];
    config.moonStats=[o[@"stats"] boolValue];
    config.moonRoute=a.route;
    __weak MLHome *weakSelf=self;
    __weak MLAttempt *weakAttempt=a;
    config.moonStarted=^{
        MLAttempt *active=weakAttempt;
        MLHome *home=weakSelf;
        if(!active||active.stopped||home.attempt!=active)return;
        active.playing=YES;[home emit:@{@"kind":@"playing",@"peer":active.peer}];
    };
    config.moonFinished=^(BOOL failed){
        dispatch_async(dispatch_get_main_queue(),^{
            MLAttempt *active=weakAttempt;
            MLHome *home=weakSelf;
            if(!active||active.stopped||home.attempt!=active)return;
            if(failed){[home fail:active code:@"stream"];return;}
            [home endAttempt];[home emit:@{@"kind":@"finished",@"peer":active.peer}];
        });
    };
    StreamFrameViewController *player=[StreamFrameViewController new];
    player.streamConfig=config;a.player=player;
    [self emit:@{@"kind":@"launching",@"peer":a.peer}];
    [self.navigationController pushViewController:player animated:NO];
    MLGeometry(player,UIInterfaceOrientationMaskLandscape);
}
- (void)dealloc {
    [[NSNotificationCenter defaultCenter] removeObserver:self];
    if(_token){long long handle=_token;dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY,0),^{MLStop(handle);});}
}
@end
