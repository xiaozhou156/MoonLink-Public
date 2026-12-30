#!/usr/bin/env python3
"""Create a native controller in a copy of the pinned upstream iOS tree."""
from pathlib import Path
import argparse,re,subprocess,plistlib,shutil,json
from bundle import bundle,base
from prepare_android import read,put,section,replace

OVER=base/'ios'
REV='adb8372cd374f923b32e4070fb4476aedcc2618a'

def appdelegate(s):
    s=replace(s,'@implementation SceneDelegate','#import "MLHome.inc"\n\n@implementation SceneDelegate')
    s=section(s,'    // Load the same storyboard UIKit used before scene adoption','    // Existing code reaches the window','''    MLNavigation *nav=[[MLNavigation alloc] initWithRootViewController:[MLHome new]];
    nav.navigationBarHidden=YES;
    self.window=[[UIWindow alloc] initWithWindowScene:(UIWindowScene*)scene];
    self.window.rootViewController=nav;
''')
    return s
def streamview(s):
    s=replace(s,'if (settings.absoluteTouchMode) {','if (!streamConfig.moonTrackpad) {',2)
    s=replace(s,'OnScreenControlsLevel level = (OnScreenControlsLevel)[settings.onscreenControls integerValue];','OnScreenControlsLevel level = OnScreenControlsLevelOff;')
    # Reuse the original three-finger keyboard, including modifier keys.
    start=s.index('            if (isInputingText) {')
    stop=s.index('                isInputingText = true;',start)
    stop=s.index('            }',stop)+len('            }')
    keyboard=s[start:stop]
    s=s[:start]+'            [self moonToggleKeyboard];'+s[stop:]
    keyboard=keyboard.replace('[keyInputField.undoManager disableUndoRegistration];','if(keyInputField.undoManager.isUndoRegistrationEnabled)[keyInputField.undoManager disableUndoRegistration];')
    s=replace(s,'- (UIBarButtonItem *)createButtonWithImageNamed:', '''- (void)moonToggleKeyboard {
'''+keyboard+'''
}
- (void)moonSetTrackpad:(BOOL)pad {
    if([touchHandler isKindOfClass:RelativeTouchHandler.class]) [touchHandler touchesCancelled:[NSSet set] withEvent:nil];
    LiSendMouseButtonEvent(BUTTON_ACTION_RELEASE, BUTTON_LEFT);
    LiSendMouseButtonEvent(BUTTON_ACTION_RELEASE, BUTTON_RIGHT);
    if(pad)touchHandler=[[RelativeTouchHandler alloc] initWithView:self];
    else touchHandler=[[AbsoluteTouchHandler alloc] initWithView:self];
}

- (UIBarButtonItem *)createButtonWithImageNamed:''')
    return s
def player(s):
    s=replace(s,'    BOOL _userIsInteracting;', '''    BOOL _userIsInteracting;
    BOOL _moonFailed;
    UIStackView *_moonBar;
    UILayoutGuide *_moonAboveKeyboard;
    NSString *_moonOverlayText;
    UIButton *_moonOpen, *_moonKeyboard, *_moonMode, *_moonStats;''')
    s=replace(s,'    [[self revealViewController] setPrimaryViewController:self];','    [self setNeedsUpdateOfSupportedInterfaceOrientations];')
    s=replace(s,'    [super viewDidLoad];','    [super viewDidLoad];\n    self.view.backgroundColor=UIColor.blackColor;')
    s=replace(s,'[NSString stringWithFormat:@"Starting %@...", self.streamConfig.appName]','@"月桥远程   ·   正在打开桌面…"')
    s=replace(s,'Tip: Swipe from the left edge to disconnect from your PC','轻点顶部工具栏可切换鼠标模式或断开连接')
    s=replace(s,'if (_settings.absoluteTouchMode) {','if (self.streamConfig != nil) {')
    s=replace(s,'        [_scrollView setDelegate:self];','''        [_scrollView setDelegate:self];
        _scrollView.scrollEnabled=!_streamConfig.moonTrackpad;
        _scrollView.delaysContentTouches=NO;''')
    s=replace(s,'    [self.view addSubview:_tipLabel];','    [self.view addSubview:_tipLabel];\n    [self moonToolbar];')
    s=replace(s,'        _overlayView.center = CGPointMake(bounds.size.width / 2, _overlayView.frame.size.height / 2);','        [self moonPlaceStats];')
    s=replace(s,'        [_streamMan stopStream];','''        [_streamMan stopStream];
        if (_streamConfig.moonFinished) {
            _streamConfig.moonFinished(_moonFailed);
            _streamConfig.moonFinished=nil;
        }''')
    s=section(s,'- (void)updateStatsOverlay {','// This will fire if the user opens control center', '''#import "MLToolbar.inc"

- (void) returnToMainFrame {
    if(self.navigationController.topViewController==self)
        [self.navigationController popToRootViewControllerAnimated:NO];
}

''')
    s=section(s,'    if (_settings.statsOverlay) {','- (void)rumble:(unsigned short)controllerNumber','''    _moonKeyboard.enabled=YES;_moonMode.enabled=YES;_moonStats.enabled=YES;
    if(_streamConfig.moonStarted)_streamConfig.moonStarted();
    [self moonSetStats];
}
- (void)connectionTerminated:(int)errorCode portTestResults:(unsigned int)results {
    _moonFailed=(errorCode!=ML_ERROR_GRACEFUL_TERMINATION);
    [self returnToMainFrame];
}
- (void) stageStarting:(const char*)stageName {
    _stageLabel.text=@"月桥远程   ·   正在打开桌面…";
}
- (void) stageComplete:(const char*)stageName {}
- (void) stageFailed:(const char*)stageName withError:(int)errorCode portTestFlags:(int)portTestFlags portTestResults:(unsigned int)portTestResults {
    [self moonDisconnectFailed];
}
- (void) launchFailed:(NSString*)message {[self moonDisconnectFailed];}

''')
    return s.replace('Slow connection to PC\\nReduce your bitrate','网络较慢，建议降低码率').replace('Poor connection to PC','网络连接不稳定')
def pair(s):
    s=section(s,'    __block NSString* deviceName = nil;', '    // The device name must be suitably escaped','''    if(self.moonSession.length!=32){
        [self finishPairing:bgId withError:@"Missing MoonLink session"];
        return;
    }
    NSString *deviceName=[@"MoonLink-" stringByAppendingString:self.moonSession];
''')
    return s
def stats(s):
    return section(s,'    uint32_t rtt, variance;','\n@end',r'''    float interval=stats.endTime-stats.startTime;
    return [NSString stringWithFormat:@"%d × %d   %@   %.1f FPS\n丢帧 %.1f%%",
            _config.width,_config.height,[connection getActiveCodecName],
            interval>0?stats.totalFrames/interval:0.,
            stats.totalFrames?100.0*stats.networkDroppedFrames/stats.totalFrames:0.];
}
''')
def connection(s):
    s=replace(s,'LiTestClientConnectivity(CONN_TEST_SERVER, 443, portFlags)','0',2)
    return replace(s,'_streamConfig.packetSize = 1392;', '_streamConfig.packetSize = 1024;')
def config(s):
    return replace(s,'@end','''@property(nonatomic) BOOL moonTrackpad;
@property(nonatomic) BOOL moonStats;
@property(nonatomic,copy) NSString *moonRoute;
@property(nonatomic) NSInteger moonRTT;
@property(nonatomic,copy) void (^moonStarted)(void);
@property(nonatomic,copy) void (^moonFinished)(BOOL failed);
@end''')
def project(s):
    s=s.replace('com.moonlight-stream.Moonlight','io.moonlink.personal')
    # An xcodebuild PRODUCT_NAME override renames dependency products too.
    # Edit the two phone configurations and leave the library and TV alone.
    s,n=re.subn(r'(INFOPLIST_FILE = "Limelight/Limelight-Info.plist";[^}]*?PRODUCT_NAME = )"\$\(TARGET_NAME\)";',
                r'\1MoonLink;',s,flags=re.S)
    if n!=2:raise ValueError('Expected two phone configurations')
    s=s.replace('MARKETING_VERSION = 9.0.2;', 'MARKETING_VERSION = 0.7.1;')
    s=s.replace('CURRENT_PROJECT_VERSION = 1;', 'CURRENT_PROJECT_VERSION = 701;')
    s=s.replace('IPHONEOS_DEPLOYMENT_TARGET = "$(RECOMMENDED_IPHONEOS_DEPLOYMENT_TARGET)";','IPHONEOS_DEPLOYMENT_TARGET = 16.0;')
    s=replace(s,'ASSETCATALOG_COMPILER_APPICON_NAME = AppIcon;', '''ASSETCATALOG_COMPILER_APPICON_NAME = MoonLinkIcon;
                PRODUCT_MODULE_NAME = Moonlight;
                OTHER_LDFLAGS = ("$(inherited)", "-framework", "WebKit", "-framework", "Security", "-framework", "CoreFoundation", "-framework", "SystemConfiguration", "-lresolv", "$(PROJECT_DIR)/Limelight/libmoonnet.a");''',2)
    # Never compile the legacy device and app-list storyboards into the phone product.
    for label in ['iPad.storyboard','iPhone.storyboard']:
        s=re.sub(r'^\s*[A-Fa-f0-9]+ /\* '+re.escape(label)+r' in Resources \*/,.*$','',s,flags=re.M)
    for number,name in enumerate(['moon.html','MoonLink.network'],1):
        build='BABACAFE'+str(number).zfill(16)
        ref='ABBACAFE'+str(number).zfill(16)
        s=replace(s,'/* Begin PBXBuildFile section */','/* Begin PBXBuildFile section */\n\t\t'+build+' /* '+name+' in Resources */ = {isa = PBXBuildFile; fileRef = '+ref+'; };')
        s=replace(s,'/* Begin PBXFileReference section */','/* Begin PBXFileReference section */\n\t\t'+ref+' /* '+name+' */ = {isa = PBXFileReference; lastKnownFileType = file; path = "Limelight/'+name+'"; sourceTree = SOURCE_ROOT; };')
        s=replace(s,'FB290CFE19B2C406004C83CF /* InfoPlist.strings in Resources */,',build+' /* '+name+' in Resources */,\n\t\t\t\tFB290CFE19B2C406004C83CF /* InfoPlist.strings in Resources */,')
    return s

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--upstream',required=True,type=Path)
    parser.add_argument('--dest',required=True,type=Path)
    parser.add_argument('--net',type=Path,default=base/'out/net/ios')
    parser.add_argument('--profile',type=Path)
    parser.add_argument('--check',action='store_true')
    args=parser.parse_args()
    src=args.upstream.resolve();out=args.dest.resolve()
    if src==out or out in src.parents or src in out.parents:raise ValueError('Use a dedicated build folder')
    if (src/'.git').exists() and subprocess.check_output(['git','rev-parse','HEAD'],cwd=src,text=True).strip()!=REV:
        raise ValueError('Use the pinned iOS commit')
    if not (src/'moonlight-common/moonlight-common-c/src/Limelight.h').exists() and not any((src/'moonlight-common').rglob('Limelight.h')):
        raise ValueError('Initialize submodules')
    if not (out/'.moonlink-ios').is_file():
        if out.exists() and any(out.iterdir()):raise ValueError('Output folder is not empty')
        shutil.copytree(src,out,ignore=shutil.ignore_patterns('.git','.github','Moonlight TV','libs','DerivedData','build','xcuserdata'),dirs_exist_ok=True)
        put(out/'.moonlink-ios',REV)
    mapping={
        'Moonlight.xcodeproj/project.pbxproj':project,
        'Limelight/AppDelegate.m':appdelegate,
        'Limelight/Input/StreamView.m':streamview,
        'Limelight/Input/StreamView.h':lambda s:replace(s,'- (void) showOnScreenControls;', '- (void)moonToggleKeyboard;\n- (void)moonSetTrackpad:(BOOL)pad;\n- (void) showOnScreenControls;'),
        'Limelight/Network/PairManager.m':pair,
        'Limelight/Network/PairManager.h':lambda s:replace(s,'@interface PairManager : NSOperation','@interface PairManager : NSOperation\n@property(nonatomic,copy) NSString *moonSession;'),
        'Limelight/Stream/StreamManager.m':stats,
        'Limelight/Stream/StreamConfiguration.h':config,
        'Limelight/Stream/Connection.m':connection,
        'Limelight/ViewControllers/StreamFrameViewController.m':player,
    }
    for name,fun in mapping.items():
        value=fun(read(src/name))
        if name=='Limelight/Input/StreamView.m':
            value=value.replace('[keyInputField setInlinePredictionType:UITextInlinePredictionTypeNo];','if (@available(iOS 17,*)) [keyInputField setInlinePredictionType:UITextInlinePredictionTypeNo];')
        put(out/name,value)
    app=out/'Limelight'
    put(app/'MLHome.inc',read(OVER/'MLHome.inc'))
    put(app/'ViewControllers/MLToolbar.inc',read(OVER/'MLToolbar.inc'))
    if not args.check:
        for name in ('libmoonnet.a','libmoonnet.h'):put(app/name,(args.net/name).read_bytes())
    # CI only sees the placeholder. The controller profile is embedded locally
    # after downloading the unsigned product and before the user's signature.
    profile=args.profile.read_text(encoding='utf-8-sig').strip() if args.profile else ''
    if profile and not re.fullmatch(r'moonlink(?:\+https)?://[0-9.]{7,15}:[0-9]{1,5}#[A-Za-z0-9_-]{180,1420}',profile):
        raise ValueError('Invalid public network profile')
    put(app/'MoonLink.network',profile or 'ML_PROFILE_PENDING')
    put(app/'moon.html',bundle())
    plist=plistlib.loads((src/'Limelight/Limelight-Info.plist').read_bytes())
    for key in ('UIMainStoryboardFile','UIMainStoryboardFile~ipad','NSBonjourServices','UIApplicationShortcutItems'):
        plist.pop(key,None)
    # Keep cleartext networking limited to the local streaming protocol.
    plist.update(CFBundleDisplayName='月桥远程',CFBundleName='MoonLink',
        NSLocalNetworkUsageDescription='在同一网络中与自己的电脑建立加密直连，以降低远程桌面的延迟。',
        NSAppTransportSecurity={'NSAllowsLocalNetworking':True,'NSExceptionDomains':{'127.0.0.1':{'NSExceptionAllowsInsecureHTTPLoads':True}}},
        UISupportedInterfaceOrientations=['UIInterfaceOrientationPortrait','UIInterfaceOrientationLandscapeLeft','UIInterfaceOrientationLandscapeRight'],
        UIViewControllerBasedStatusBarAppearance=True,UIStatusBarHidden=False)
    plist['UISupportedInterfaceOrientations~ipad']=plist['UISupportedInterfaceOrientations']+['UIInterfaceOrientationPortraitUpsideDown']
    put(app/'Limelight-Info.plist',plistlib.dumps(plist,sort_keys=False))
    icon=app/'Images.xcassets/MoonLinkIcon.appiconset'
    put(icon/'MoonLinkIcon.png',(OVER/'MoonLinkIcon.png').read_bytes())
    put(icon/'Contents.json',json.dumps(dict(images=[dict(size='1024x1024',idiom='universal',platform='ios',filename='MoonLinkIcon.png')],info=dict(author='xcode',version=1)),indent=2))
    print('Prepared native iOS client at',out)
if __name__=='__main__':main()
