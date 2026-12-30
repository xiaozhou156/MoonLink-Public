// SPDX-License-Identifier: GPL-3.0-or-later
// Imported inside StreamFrameViewController's implementation.
- (BOOL)prefersStatusBarHidden { return YES; }
- (UIInterfaceOrientationMask)supportedInterfaceOrientations { return UIInterfaceOrientationMaskLandscape; }
- (UIButton*)moonButton:(NSString*)title symbol:(NSString*)symbol action:(SEL)action {
    UIButtonConfiguration *cfg=[UIButtonConfiguration plainButtonConfiguration];
    cfg.image=[UIImage systemImageNamed:symbol withConfiguration:[UIImageSymbolConfiguration configurationWithPointSize:15 weight:UIImageSymbolWeightMedium]];
    cfg.imagePadding=5;
    cfg.contentInsets=NSDirectionalEdgeInsetsMake(0,10,0,10);
    cfg.baseForegroundColor=UIColor.whiteColor;
    if(title.length)cfg.attributedTitle=[[NSAttributedString alloc] initWithString:title attributes:@{NSFontAttributeName:[UIFont systemFontOfSize:13 weight:UIFontWeightSemibold]}];
    UIButton *button=[UIButton buttonWithConfiguration:cfg primaryAction:nil];
    button.layer.cornerRadius=12;
    button.layer.cornerCurve=kCACornerCurveContinuous;
    [button addTarget:self action:action forControlEvents:UIControlEventTouchUpInside];
    [button.heightAnchor constraintEqualToConstant:42].active=YES;
    [button.widthAnchor constraintGreaterThanOrEqualToConstant:40].active=YES;
    return button;
}
- (void)moonToolbar {
    _moonBar=[UIStackView new];
    _moonBar.axis=UILayoutConstraintAxisHorizontal;_moonBar.spacing=2;_moonBar.alignment=UIStackViewAlignmentCenter;
    _moonBar.backgroundColor=[UIColor colorWithWhite:0.14 alpha:0.95];
    _moonBar.layoutMarginsRelativeArrangement=YES;_moonBar.layoutMargins=UIEdgeInsetsMake(4,4,4,4);
    _moonBar.layer.cornerRadius=17;_moonBar.layer.cornerCurve=kCACornerCurveContinuous;
    _moonBar.layer.borderWidth=0.5;_moonBar.layer.borderColor=[UIColor colorWithWhite:1 alpha:0.2].CGColor;
    _moonBar.translatesAutoresizingMaskIntoConstraints=NO;
    UIButton *hide=[self moonButton:nil symbol:@"chevron.up" action:@selector(moonToggleBar)];
    hide.accessibilityLabel=@"收起工具栏";
    _moonKeyboard=[self moonButton:@"键盘" symbol:@"keyboard" action:@selector(moonKeyboard)];
    _moonMode=[self moonButton:_streamConfig.moonTrackpad?@"触控板":@"触摸" symbol:@"computermouse" action:@selector(moonChangeMode)];
    _moonStats=[self moonButton:@"性能" symbol:@"waveform.path.ecg" action:@selector(moonShowStats)];
    UIButton *quit=[self moonButton:@"断开" symbol:@"power" action:@selector(returnToMainFrame)];
    quit.backgroundColor=[UIColor colorWithRed:.39 green:.21 blue:.23 alpha:1];
    UIButtonConfiguration *cfg=quit.configuration;cfg.baseForegroundColor=[UIColor colorWithRed:1 green:.69 blue:.72 alpha:1];quit.configuration=cfg;
    for(UIButton *button in @[hide,_moonKeyboard,_moonMode,_moonStats,quit])[_moonBar addArrangedSubview:button];
    self.navigationController.interactivePopGestureRecognizer.enabled=NO;
    _moonKeyboard.enabled=NO;_moonMode.enabled=NO;_moonStats.enabled=NO;
    [self.view addSubview:_moonBar];
    _moonOpen=[self moonButton:nil symbol:@"minus" action:@selector(moonToggleBar)];
    _moonOpen.accessibilityLabel=@"展开工具栏";
    _moonOpen.backgroundColor=[UIColor colorWithWhite:0.14 alpha:.85];_moonOpen.hidden=YES;
    _moonOpen.translatesAutoresizingMaskIntoConstraints=NO;
    [self.view addSubview:_moonOpen];
    self.view.keyboardLayoutGuide.followsUndockedKeyboard=YES;
    // Let UIKit relayout the HUD when the keyboard or its accessory moves.
    // Leave the stream frame and zoom untouched.
    _moonAboveKeyboard=[UILayoutGuide new];
    [self.view addLayoutGuide:_moonAboveKeyboard];
    UILayoutGuide *safe=self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [_moonAboveKeyboard.leadingAnchor constraintEqualToAnchor:safe.leadingAnchor],
        [_moonAboveKeyboard.trailingAnchor constraintEqualToAnchor:safe.trailingAnchor],
        [_moonAboveKeyboard.topAnchor constraintEqualToAnchor:self.view.topAnchor],
        [_moonAboveKeyboard.bottomAnchor constraintEqualToAnchor:self.view.keyboardLayoutGuide.topAnchor],
        [_moonBar.centerXAnchor constraintEqualToAnchor:safe.centerXAnchor],
        [_moonBar.topAnchor constraintEqualToAnchor:safe.topAnchor constant:6],
        [_moonBar.widthAnchor constraintLessThanOrEqualToAnchor:safe.widthAnchor constant:-8],
        [_moonOpen.centerXAnchor constraintEqualToAnchor:safe.centerXAnchor],
        [_moonOpen.topAnchor constraintEqualToAnchor:safe.topAnchor constant:3],
        [_moonOpen.widthAnchor constraintEqualToConstant:76]
    ]];
}
- (void)moonToggleBar {
    _moonBar.hidden=!_moonBar.hidden;_moonOpen.hidden=!_moonBar.hidden;
    [self moonPlaceStats];
}
- (void)moonKeyboard { [_streamView moonToggleKeyboard]; }
- (void)moonChangeMode {
    BOOL pad=!_streamConfig.moonTrackpad;
    _streamConfig.moonTrackpad=pad;
    [_scrollView setZoomScale:1.0 animated:NO];_scrollView.scrollEnabled=!pad;
    [_streamView moonSetTrackpad:pad];
    UIButtonConfiguration *cfg=_moonMode.configuration;
    cfg.attributedTitle=[[NSAttributedString alloc] initWithString:pad?@"触控板":@"触摸"
                         attributes:@{NSFontAttributeName:[UIFont systemFontOfSize:13 weight:UIFontWeightSemibold]}];
    _moonMode.configuration=cfg;
}
- (void)moonShowStats {
    _streamConfig.moonStats=!_streamConfig.moonStats;
    [self moonSetStats];
}
- (void)moonSetStats {
    [_statsUpdateTimer invalidate];_statsUpdateTimer=nil;
    _moonStats.backgroundColor=_streamConfig.moonStats?[UIColor colorWithRed:.2 green:.27 blue:.38 alpha:1]:UIColor.clearColor;
    if(!_streamConfig.moonStats){[self updateOverlayText:nil];return;}
    __weak typeof(self) weakSelf=self;
    _statsUpdateTimer=[NSTimer scheduledTimerWithTimeInterval:1.0 repeats:YES block:^(NSTimer *timer){
        if(!weakSelf){[timer invalidate];return;}
        [weakSelf updateStatsOverlay];
    }];
    [self updateStatsOverlay];
}
- (void)updateStatsOverlay {
    NSString *route=@{@"https":@"加密中转",@"turn":@"高速中转",@"direct":@"局域网直连",@"p2p":@"P2P 直连"}[_streamConfig.moonRoute?:@""]?:@"月桥网络";
    NSString *ping=_streamConfig.moonRTT>0?[NSString stringWithFormat:@"  ·  %ld ms",(long)_streamConfig.moonRTT]:@"";
    NSString *metrics=[_streamMan getStatsOverlayText]?:@"正在统计…";
    [self updateOverlayText:[NSString stringWithFormat:@"%@%@\n%@",route,ping,metrics]];
}
- (void)updateOverlayText:(NSString*)text {
    _moonOverlayText=[text copy];
    if(!text.length){_overlayView.hidden=YES;return;}
    if(!_overlayView){
        _overlayView=[UITextView new];_overlayView.editable=NO;_overlayView.selectable=NO;
        _overlayView.scrollEnabled=NO;_overlayView.userInteractionEnabled=NO;
        _overlayView.backgroundColor=[UIColor colorWithWhite:.11 alpha:.84];
        _overlayView.textColor=UIColor.whiteColor;
        _overlayView.textContainer.lineFragmentPadding=0;
        _overlayView.font=[UIFont monospacedDigitSystemFontOfSize:12 weight:UIFontWeightMedium];
        _overlayView.layer.cornerRadius=11;
        [self.view addSubview:_overlayView];
    }
    [self moonPlaceStats];
}
- (void)moonPlaceStats {
    if(!_moonOverlayText.length)return;
    CGRect safe=self.view.safeAreaLayoutGuide.layoutFrame;
    CGRect keyboard=CGRectIntersection(safe,self.view.keyboardLayoutGuide.layoutFrame);
    CGRect available=CGRectIntersection(safe,_moonAboveKeyboard.layoutFrame);
    CGRect bar=_moonBar.hidden?_moonOpen.frame:_moonBar.frame;
    BOOL compact=!CGRectIsEmpty(keyboard),beside=NO,stacked=NO;
    CGFloat x=CGRectGetMinX(safe)+12, y=CGRectGetMaxY(bar)+9;
    CGFloat width=CGRectGetWidth(safe)-24, pad=compact?5:8;
    CGFloat bottom=CGRectGetMaxY(safe)-8;
    NSString *value=_moonOverlayText;
    if(compact){
        CGFloat line=ceil(_overlayView.font.lineHeight)+2;
        bottom=MIN(CGRectGetMaxY(available),CGRectGetMinY(keyboard))-8;
        pad=MIN(pad,floor((bottom-y-line)/2));
        beside=pad<3;
        if(beside){
            // Keep the controls tappable, even with a large input accessory.
            pad=5;
            y=CGRectGetMidY(bar)-line/2-pad;
            width=CGRectGetMinX(bar)-x-8;
            // A floating iPad keyboard can leave a larger space below it.
            if(CGRectGetMaxY(keyboard)+line+2*pad+16<=CGRectGetMaxY(safe)){
                y=CGRectGetMaxY(keyboard)+8;
                bottom=CGRectGetMaxY(safe)-8;
                width=CGRectGetWidth(safe)-24;
                beside=NO;
            }
        }
        NSArray<NSString *> *rows=[value componentsSeparatedByString:@"\n"];
        NSString *fps=rows.count>1?[rows[1] componentsSeparatedByString:@"   "].lastObject:@"";
        NSString *delay=[rows.firstObject componentsSeparatedByString:@"  ·  "].lastObject;
        NSString *brief=[fps hasSuffix:@" FPS"]?[NSString stringWithFormat:@"%@   ·   %@",delay,fps]:delay;
        NSString *pair=beside&&[fps hasSuffix:@" FPS"]&&bottom>=CGRectGetMaxY(bar)?[NSString stringWithFormat:@"%@\n%@",delay,fps]:@"";
        value=nil;
        for(NSString *candidate in @[[rows componentsJoinedByString:@"   |   "],brief,pair,delay]){
            if(!candidate.length)continue;
            CGFloat needed=0;
            for(NSString *part in [candidate componentsSeparatedByString:@"\n"]){
                CGFloat w=ceil([part sizeWithAttributes:@{NSFontAttributeName:_overlayView.font}].width)+26;
                needed=MAX(needed,w);
            }
            if(needed>width)continue;
            stacked=[candidate isEqualToString:pair];
            value=candidate;width=needed;
            if(!beside)x=CGRectGetMidX(safe)-width/2;
            break;
        }
    }else width=MIN(270,width);
    if(!value.length||width<=24||y<CGRectGetMinY(safe)||y>=bottom){_overlayView.hidden=YES;return;}
    UIEdgeInsets padding=UIEdgeInsetsMake(pad,12,pad,12);
    if(!UIEdgeInsetsEqualToEdgeInsets(_overlayView.textContainerInset,padding))_overlayView.textContainerInset=padding;
    NSTextAlignment alignment=stacked?NSTextAlignmentCenter:NSTextAlignmentLeft;
    if(_overlayView.textAlignment!=alignment)_overlayView.textAlignment=alignment;
    if(![_overlayView.text isEqualToString:value])_overlayView.text=value;
    CGFloat height=ceil([_overlayView sizeThatFits:CGSizeMake(width,CGFLOAT_MAX)].height);
    if(beside)y=MAX(CGRectGetMinY(safe)+3,CGRectGetMidY(bar)-height/2);
    _overlayView.hidden=y+height>bottom;
    if(!_overlayView.hidden)_overlayView.frame=CGRectMake(x,y,width,height);
}
- (void)moonDisconnectFailed {
    _moonFailed=YES;[self returnToMainFrame];
}
