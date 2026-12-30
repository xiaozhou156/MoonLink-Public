// MoonLink native streaming overlays. SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include <QImage>
#include <QPainter>
#include <QPainterPath>
#include <QLinearGradient>
#include <QRegularExpression>
#include <QFontMetrics>
#include <QMap>
#include <QStringList>
#include <atomic>
#include <cmath>

namespace MoonHud {
inline std::atomic<int> scalePercent{100};
// Only the local client pipe can update this indicator. Both the SDL
// toolbar and the decoder's performance overlay read the same snapshot.
inline std::atomic<int> transport{0};
inline bool updateTransport(const QByteArray& command){
    auto parts=command.split(' ');
    if(parts.size()!=3||parts[0]!="link")return false;
    int kind=parts[1]=="direct"||parts[1]=="p2p"?1:parts[1]=="https"?2:parts[1]=="turn"?3:0;
    bool valid=false;int rtt=parts[2].toInt(&valid);
    if(!kind||!valid||rtt<0||rtt>9999)return false;
    int current=kind*10000+rtt;
    return transport.exchange(current)/10000!=kind;
}
inline QString transportLabel(int value){
    QString label=value/10000==1?"P2P 直连":value/10000==2?"VPS 中转 · HTTPS":value/10000==3?"VPS 中转 · UDP":"";
    return value%10000?label+QString("   %1 ms").arg(value%10000):label;
}
inline double scale(){ return scalePercent.load(std::memory_order_relaxed)*.01; }
inline void sizeFor(int w,int h){
    // Keep the bar within a small window while remaining legible on a 4K panel.
    double s=qMin(qBound(1.,h/1080.,2.),qMin(w/640.,h/474.));
    scalePercent.store(qBound(16,qRound(100*s),200),std::memory_order_relaxed);
}
constexpr int itemWidth=76;
constexpr int itemStart=114;
constexpr int steps=6;
constexpr int width=592;
constexpr int height=108;
constexpr int dockWidth=274;
constexpr int dockHeight=43;
inline QImage layer(int w,int h){
    double s=scale();
    QImage im(qRound(w*s),qRound(h*s),QImage::Format_ARGB32);
    im.setDevicePixelRatio(s);
    im.fill(Qt::transparent);
    return im;
}
inline int target(int x,int y,int screenWidth){
    auto s=scale();
    int left=(screenWidth-qRound(width*s))/2;
    x=qFloor((x-left)/s)-itemStart;
    y=qFloor(y/s);
    return x<0||x>=steps*itemWidth||y<18||y>78?-1:x/itemWidth;
}
// The persistent desktop strip has three fixed targets. The disconnect
// confirmation deliberately stays under the same pointer as the first click.
constexpr int showTools=6;
inline int dockTarget(int x,int y,int screenWidth){
    const auto s=scale();
    const int left=(screenWidth-qRound(dockWidth*s))/2;
    x=qFloor((x-left)/s);y=qFloor(y/s);
    if(y<0||y>=36||x<6||x>=268)return -1;
    return x<95?showTools:x<188?2:4;
}
inline void prep(QPainter& p){
    p.setRenderHints(QPainter::Antialiasing|QPainter::TextAntialiasing|QPainter::SmoothPixmapTransform);
}
inline QFont face(int n,int weight=400){
    QFont f(QStringLiteral("Microsoft YaHei UI"));
    f.setPixelSize(n); f.setWeight(QFont::Weight(weight));return f;
}
inline void text(QPainter& p,QString t,int x,int y,int w,int h,int n,QColor c,int weight=400,int align=Qt::AlignCenter) {
    p.setFont(face(n,weight));p.setPen(c);
    p.drawText(QRectF(x,y,w,h),align|Qt::AlignVCenter,t);
}
inline void box(QPainter& p,QRectF r,qreal corner=16) {
    p.setPen(Qt::NoPen);
    for(int i=5;i>0;i--){
        p.setBrush(QColor(0,0,0,7));p.drawRoundedRect(r.adjusted(-i,1-i,i,2+i),corner+i,corner+i);
    }
    p.setPen(QColor(255,255,255,32));p.setBrush(QColor(32,33,36,245));
    p.drawRoundedRect(r,corner,corner);
}
inline void brand(QPainter& p,int x,int y,int n){
    p.save();p.translate(x,y);p.scale(n/32.,n/32.);
    QLinearGradient g(1,0,29,32);g.setColorAt(0,QColor("#75b9ff"));g.setColorAt(.58,QColor("#3b74ff"));g.setColorAt(1,QColor("#5146ff"));
    p.setPen(Qt::NoPen);p.setBrush(g);p.drawRoundedRect(QRectF(0,0,32,32),10,10);
    QPainterPath moon,hole;moon.addEllipse(QPointF(14,16),10,10);hole.addEllipse(QPointF(18.7,11.7),9.6,9.6);
    p.fillPath(moon.subtracted(hole),Qt::white);
    QPainterPath star;star.moveTo(22,6);star.quadTo(22,11,27,11);star.quadTo(22,11,22,16);star.quadTo(22,11,17,11);star.quadTo(22,11,22,6);p.fillPath(star,Qt::white);p.restore();
}
inline void glyph(QPainter& p,int i,int x,int y,QColor c,bool full=false){
    p.save();p.translate(x,y);
    p.setPen(QPen(c,1.7,Qt::SolidLine,Qt::RoundCap,Qt::RoundJoin));p.setBrush(Qt::NoBrush);
    switch(i){
    case 0:
        for(int a=0;a<4;a++){
            if(full){p.drawLine(3,9,3,3);p.drawLine(3,3,9,3);}
            else {p.drawLine(3,9,9,9);p.drawLine(9,9,9,3);}
            p.rotate(90);
        }break;
    case 1:
        p.drawRoundedRect(QRectF(-7,-10,14,20),7,7);p.drawLine(0,-6,0,-2);break;
    case 2:
        p.drawLine(-9,8,-9,2);p.drawLine(-3,8,-3,-5);p.drawLine(3,8,3,-1);p.drawLine(9,8,9,-9);break;
    case 3:
        p.drawRoundedRect(QRectF(-10,-8,20,16),3,3);p.drawLine(-4,4,4,4);break;
    case 4:
        p.drawArc(QRectF(-9,-9,18,18),130*16,280*16);p.drawLine(0,-10,0,-1);break;
    case 5:
        p.drawLine(-7,3,0,-4);p.drawLine(0,-4,7,3);break;
    }
    p.restore();
}
inline QImage dock(int hover,bool stats,bool confirm){
    auto im=layer(dockWidth,dockHeight);QPainter p(&im);prep(p);
    box(p,QRectF(6,-10,262,46),13);
    p.setPen(QColor(255,255,255,36));
    p.drawLine(95,8,95,26);p.drawLine(188,8,188,26);
    for(int i=0;i<3;i++){
        int action=i==0?showTools:i==1?2:4;
        int x=i==0?6:i==1?95:188;
        int w=i==0?89:i==1?93:80;
        bool focus=action==hover;
        QColor ink=i==2?"#ffb4ab":focus||i==1&&stats?"#b7d4ff":"#e8eaed";
        if(focus||i==1&&stats||i==2&&confirm){
            p.setPen(Qt::NoPen);p.setBrush(i==2?"#583539":focus?"#384659":"#2f3d53");
            p.drawRoundedRect(QRectF(x+3,2,w-6,31),9,9);
        }
        if(i==0){
            brand(p,x+9,8,19);
            text(p,confirm?"取消":"操作栏",x+30,1,40,32,12,ink,500);
            p.setPen(QPen(ink,1.5,Qt::SolidLine,Qt::RoundCap,Qt::RoundJoin));
            p.drawLine(x+71,16,x+75,20);p.drawLine(x+75,20,x+79,16);
        }else{
            p.save();p.translate(x+(i==1?17:14),17);p.scale(.68,.68);glyph(p,action,0,0,ink);p.restore();
            text(p,i==1?(stats?"关闭统计":"性能统计"):(confirm?"确认断开":"断开"),x+(i==1?27:21),1,w-(i==1?32:25),32,12,ink,500);
        }
    }
    return im;
}
// key = hovered, fullscreen, absolute mouse, stats, confirmation, auto-quit, hint, compact
inline QImage bar(const QString& key){
    auto f=key.split(',');
    int hover=f.value(0).toInt();bool full=f.value(1)=="1",absolute=f.value(2)=="1",stats=f.value(3)=="1",confirm=f.value(4)=="1",quit=f.value(5)=="1",hint=f.value(6)=="1";
    if(f.value(7)=="1")return dock(hover,stats,confirm);
    auto im=layer(width,height);QPainter p(&im);prep(p);box(p,QRectF(10,12,width-20,68),18);
    brand(p,28,29,34);text(p,"月桥",66,22,42,26,15,"#f4f5f6",600);
    const int link=transport.load();
    const bool via=link>=20000;
    p.setPen(Qt::NoPen);p.setBrush(QColor(via?"#ffd080":"#67dbab"));p.drawEllipse(QPointF(72,56),3,3);
    text(p,via?"中转":link?"直连":"在线",78,44,28,22,11,via?"#ffe0a9":"#a5d8c6",400);
    p.setPen(QColor(255,255,255,28));p.drawLine(114,27,114,65);
    QStringList labels{full?"窗口化":"全屏",absolute?"游戏鼠标":"桌面鼠标",stats?"关闭统计":"性能统计","最小化",confirm?"确认断开":"断开",confirm?"取消":"收起"};
    for(int i=0;i<steps;i++){
        int x=itemStart+i*itemWidth;
        bool focus=hover==i;
        QColor c=i==4?QColor("#ffaaa5"):focus||i==2&&stats?QColor("#aacaff"):QColor("#e8eaed");
        if(focus||i==2&&stats||i==4&&confirm){
            p.setPen(Qt::NoPen);p.setBrush(i==4?QColor("#583539"):focus?QColor("#354359"):QColor("#2d3849"));
            p.drawRoundedRect(QRectF(x+4,18,itemWidth-8,56),11,11);
        }
        glyph(p,i,x+itemWidth/2,35,c,full);text(p,labels[i],x,48,itemWidth,22,12,c,500);
    }
    QString tip=confirm?(quit?"将同时关闭主机应用，未保存的内容可能丢失":"仅断开串流，主机应用将继续运行"):(hint?"Ctrl + Alt + F12   操作栏       Ctrl + Alt + Shift + Q   断开":"← →  选择      Enter  执行      Esc  收起");
    if(link&&!confirm)tip=transportLabel(link)+"     ·     "+tip;
    int n=QFontMetrics(face(11)).horizontalAdvance(tip)+28;
    p.setPen(Qt::NoPen);p.setBrush(QColor(27,28,30,220));
    p.drawRoundedRect(QRectF((width-n)/2,83,n,23),11,11);
    text(p,tip,0,83,width,23,11,confirm?"#ffb4ab":"#e2e4e9");
    return im;
}

inline QImage stats(QString value,bool withBar=true,bool compact=false){
    static const QMap<QString,QString> names={
        {"Incoming frame rate from network","接收帧率"},{"Decoding frame rate","解码帧率"},{"Rendering frame rate","渲染帧率"},
        {"Host processing latency min/max/average","主机处理  最小 / 最大 / 均值"},
        {"Frames dropped by your network connection","网络丢帧"},{"Frames dropped due to network jitter","抖动丢帧"},
        {"Average network latency","网络延迟"},{"Average decoding time","解码耗时"},{"Average frame queue delay","帧队列延迟"},
        {"Average rendering time (including monitor V-sync latency)","渲染耗时（含垂直同步）"},{"Bitrate","视频码率"}
    };
    QList<QPair<QString,QString>> rows;
    QString format;
    for(auto line:value.split('\n',Qt::SkipEmptyParts)){
        int pos=line.indexOf(": ");
        if(pos<0)continue;
        auto k=line.left(pos).trimmed(),v=line.mid(pos+2).trimmed();
        if(k=="Video stream"){
            format=v.replace(" (Codec: ","   ·   ").remove(")").replace("x"," × ");continue;
        }
        v.replace("(variance: ","(波动 ").replace(", Peak (","  峰值 (").replace("): ",") ");
        rows.append({names.value(k,k),v});
    }
    int h=87+int(rows.size())*25;
    int offset=withBar?(compact?38:106):6;
    auto im=layer(368,h+offset+20);QPainter p(&im);prep(p);
    p.translate(0,offset);
    box(p,QRectF(16,10,338,h),16);brand(p,33,26,22);
    text(p,"性能统计",64,23,108,27,15,"#f1f3f4",600,Qt::AlignLeft);
    int link=transport.load();
    text(p,link?transportLabel(link):QStringLiteral("Ctrl + Alt + Shift + S"),147,24,188,24,11,link>=20000?"#ffe0a9":link?"#91e5c9":"#a3a7af",400,Qt::AlignRight);
    text(p,format.isEmpty()?QStringLiteral("正在采集画面数据…"):format,33,52,312,23,12,"#afceff",500,Qt::AlignLeft);
    int y=84;
    for(auto row:rows){
        if(y==84||row.first=="网络丢帧"||row.first=="解码耗时"){
            p.setPen(QColor(255,255,255,21));p.drawLine(34,y-3,336,y-3);
        }
        text(p,row.first,33,y,169,23,12,"#bdc1c6",400,Qt::AlignLeft);
        bool highlight=row.first=="网络延迟"||row.first=="渲染帧率";
        int space=298-QFontMetrics(face(12)).horizontalAdvance(row.first);
        int n=QFontMetrics(face(13,500)).horizontalAdvance(row.second)>space?11:13;
        text(p,row.second,337-space,y,space,23,n,highlight?"#91e5c9":"#f1f3f4",500,Qt::AlignRight); y+=25;
    }
    return im;
}
inline QImage status(QString data){
    bool pad=data.startsWith("Gamepad");
    QString info=pad?"手柄鼠标模式已开启，长按 Start 键关闭":data.contains("Reduce")?"连接不稳定，建议降低视频码率":data.contains("connection")?"网络波动，画面可能出现卡顿":data.replace('\n',"  ");
    int w=qBound(240,QFontMetrics(face(14)).horizontalAdvance(info)+86,615);
    auto im=layer(w+10,79);QPainter p(&im);prep(p);
    box(p,QRectF(16,9,w-16,49),15);
    QColor accent=pad?QColor("#8ab4f8"):QColor("#fdd396");p.setBrush(accent);p.setPen(Qt::NoPen);p.drawEllipse(QPointF(43,34),9,9);
    text(p,pad?"i":"!",34,22,18,22,13,"#292a2d",700);text(p,info,64,13,w-72,41,14,"#f4f5f6",400,Qt::AlignLeft);return im;
}
inline const char* sample(){
    return "Video stream: 2560x1440 120.00 FPS (Codec: HEVC)\nBitrate: 78.6 Mbps, Peak (5s): 91.2\n"
     "Incoming frame rate from network: 120.00 FPS\nDecoding frame rate: 119.96 FPS\nRendering frame rate: 119.94 FPS\n"
     "Host processing latency min/max/average: 1.2/3.5/2.3 ms\nFrames dropped by your network connection: 0.00%\n"
     "Frames dropped due to network jitter: 0.00%\nAverage network latency: 12 ms (variance: 1 ms)\n"
     "Average decoding time: 1.83 ms\nAverage frame queue delay: 0.25 ms\nAverage rendering time (including monitor V-sync latency): 1.17 ms\n";
}
inline bool preview(const QString& background,const QString& filename,bool compact=false){
    const int prior=transport.load();
    updateTransport("link direct 12");
    QImage canvas(1440,900,QImage::Format_ARGB32);canvas.fill(QColor("#303134"));
    QImage source(background);QPainter p(&canvas);prep(p);
    if(!source.isNull()){
        auto photo=source.scaled(canvas.size(),Qt::KeepAspectRatioByExpanding,Qt::SmoothTransformation);
        p.drawImage((canvas.width()-photo.width())/2,(canvas.height()-photo.height())/2,photo);
    }
    auto strip=bar(compact?"-1,1,1,1,0,0,0,1":"2,1,1,1,0,0,0,0");
    p.drawImage((canvas.width()-strip.width())/2,0,strip);
    p.drawImage(0,0,stats(QString::fromUtf8(sample()),true,compact));
    p.setPen(Qt::NoPen);p.setBrush(QColor(26,27,30,208));p.drawRoundedRect(QRectF(1181,838,237,41),20,20);
    text(p,"月桥远程    ·    串流预览    ·    示例数据",1181,838,237,41,12,"#e8eaed");
    p.end();transport.store(prior);return canvas.save(filename,"PNG");
}
}

