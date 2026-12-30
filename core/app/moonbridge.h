// MoonLink 0.3, local frontend event bridge. Based on Moonlight Qt v6.2.0.
// SPDX-License-Identifier: GPL-3.0-only
#pragma once
#include "streaming/video/moonhud.h"
#include <QJsonObject>
#include <QJsonArray>
#include <QJsonDocument>
#include <QWindow>
#include <QGuiApplication>
#include <QRegularExpression>
#include <QThreadPool>
#include <QSettings>
#include <QTimer>
#include <QScreen>
#include <cstdio>
#include "backend/computermanager.h"
#include "settings/mappingmanager.h"
#include "streaming/session.h"
#include "cli/commandlineparser.h"
#include "cli/pair.h"
#include "cli/startstream.h"
#include "cli/quitstream.h"
#include "cli/listapps.h"

namespace MoonLink {
inline void send(QJsonObject body) {
    const auto bytes=QJsonDocument(body).toJson(QJsonDocument::Compact)+'\n';
    static QMutex m;
    QMutexLocker locker(&m);
    fwrite(bytes.constData(),1,bytes.size(),stdout);
    fflush(stdout);
}
inline void event(const QString& kind,const QString& text={}) {
    QString message=text;
    message.replace("Moonlight","月桥远程");
    send({{"event",kind},{"message",message}});
}
inline bool stopRequested(){
    static const bool controlled=qEnvironmentVariableIsSet("MOONLINK_CONTROL");
    if(!controlled)return false;
    static QMutex input;
    QMutexLocker lock(&input);
    static QByteArray lines;
    static Uint32 previousTick=0;
    Uint32 tick=SDL_GetTicks();
    if(tick-previousTick<80)return false;
    previousTick=tick;
    auto in=GetStdHandle(STD_INPUT_HANDLE);
    if(!in||in==INVALID_HANDLE_VALUE||GetFileType(in)!=FILE_TYPE_PIPE)return false;
    DWORD n=0,count=0;
    if(!PeekNamedPipe(in,nullptr,0,nullptr,&n,nullptr))return GetLastError()==ERROR_BROKEN_PIPE;
    char b[512]={};
    if(n&&ReadFile(in,b,qMin<DWORD>(n,sizeof(b)),&count,nullptr)){
        lines.append(b,int(count));
        int pos;
        while((pos=lines.indexOf('\n'))>=0){
            auto cmd=lines.left(pos).trimmed();
            lines.remove(0,pos+1);
            if(cmd=="stop")return true;
            if(MoonHud::updateTransport(cmd))event("route",MoonHud::transportLabel(MoonHud::transport.load()));
        }
        if(lines=="stop"){lines.clear();return true;}
        if(lines.size()>128)lines.clear();
    }
    return false;
}
inline QJsonObject hostInfo(NvComputer* h) {
    QReadLocker lock(&h->lock);
    QJsonArray aliases;
    auto addr=[](const NvAddress& a){return a.isNull()?QString():(a.port()==DEFAULT_HTTP_PORT?a.address():a.toString());};
    for(auto a:{h->manualAddress,h->localAddress,h->remoteAddress,h->ipv6Address,h->activeAddress}) {
        if(!a.isNull()&&!aliases.contains(addr(a)))aliases.append(addr(a));
    }
    QString current,quick;
    QJsonArray excluded;
    for (auto &a:h->appList){
        if(a.id==h->currentGameId)current=a.name;
        if(a.directLaunch&&!a.hidden)quick=a.name;
        if(a.hidden)excluded.append(a.name);
    }
    return {{"name",h->name},{"uuid",h->uuid},{"direct",quick},{"hidden",excluded},{"addresses",aliases},
        {"address",!h->activeAddress.isNull()?addr(h->activeAddress):aliases.isEmpty()?QString():aliases.first().toString()},
        {"online",h->state==NvComputer::CS_ONLINE},{"known",h->state!=NvComputer::CS_UNKNOWN},
        {"paired",h->pairState==NvComputer::PS_PAIRED||(h->pairState==NvComputer::PS_UNKNOWN&&!h->serverCert.isNull())},
        {"mac",QString::fromLatin1(h->macAddress.toHex(':'))},{"gpu",h->gpuModel},{"version",h->appVersion},
        {"server",h->gfeVersion},{"application",current},{"currentId",h->currentGameId},{"apps",int(h->appList.size())},
        {"local",addr(h->localAddress)},{"manual",addr(h->manualAddress)},{"remote",addr(h->remoteAddress)},
        {"ipv6",addr(h->ipv6Address)},{"codecMask",int(h->serverCodecModeSupport)}};
}
inline int savedLibrary(){
    QSettings settings;
    int count=settings.beginReadArray("hostsbackup");
    if(count==0){settings.endArray();count=settings.beginReadArray("hosts");}
    QJsonArray results;
    for(int i=0;i<count;++i){
        settings.setArrayIndex(i);
        NvComputer host(settings);
        results.append(hostInfo(&host));
    }
    settings.endArray();
    send({{"event","library"},{"hosts",results},{"auto",settings.value("mdns",true).toBool()},{"unlock",settings.value("unlockbitrate",false).toBool()}});
    return 0;
}
inline void done(int code=0){ QCoreApplication::exit(code); }
inline void fail(const QString& message){ event("error",message); done(2); }
inline void pads(QString action){
    if(SDL_InitSubSystem(SDL_INIT_JOYSTICK|SDL_INIT_GAMECONTROLLER)!=0){fail("手柄初始化失败");return;}
    MappingManager mappings;
    mappings.applyMappings();
    QString guid=qEnvironmentVariable("MOONLINK_PAD");
    QString update=qEnvironmentVariable("MOONLINK_MAPPING");
    if(action=="map"||action=="unmap"){
        if(!QRegularExpression("^[0-9a-fA-F]{32}$").match(guid).hasMatch()){fail("手柄标识无效");return;}
        if(action=="map"){
            QString config=guid+",MoonLink Controller,"+update+",platform:Windows,";
            if(update.size()>1600||!QRegularExpression("^[a-z0-9:,~.+-]+$").match(update).hasMatch()||SDL_GameControllerAddMapping(config.toUtf8().constData())<0){
                fail("按键映射格式无效");return;
            }
            mappings.addMapping(config);
        }else mappings.removeMapping(guid);
        mappings.save();
        event("saved");done();return;
    }
    QJsonArray out;
    for(int i=0;i<SDL_NumJoysticks();++i){
        auto g=SDL_JoystickGetDeviceGUID(i);
        char id[64]={};SDL_JoystickGetGUIDString(g,id,64);
        char* info=SDL_GameControllerMappingForDeviceIndex(i);
        QString mapping=QString::fromUtf8(info?info:"");
        SDL_free(info);
        QJsonObject pad{{"name",QString::fromUtf8(SDL_JoystickNameForIndex(i))},{"guid",QString::fromLatin1(id)},{"mapping",mapping}};
        auto joy=SDL_JoystickOpen(i);
        if(joy){
            pad["buttons"]=SDL_JoystickNumButtons(joy);
            pad["axes"]=SDL_JoystickNumAxes(joy);
            pad["hats"]=SDL_JoystickNumHats(joy);
            SDL_JoystickClose(joy);
        }
        out.append(pad);
    }
    send({{"event","pads"},{"pads",out}});done();
}

inline void run(QGuiApplication& app,GlobalCommandLineParser::ParseResult action,const QString& verb) {
    app.setQuitOnLastWindowClosed(false);
    if(verb=="osd-preview"){
        QTimer::singleShot(0,&app,[](){
            if (MoonHud::preview(qEnvironmentVariable("MOONLINK_WALLPAPER"),"osd-preview.png",
                                 qEnvironmentVariableIsSet("MOONLINK_COMPACT_PREVIEW"))){
                event("preview");done();
            }else fail("无法生成预览");
        });
        return;
    }
    if(verb=="hardware"){
        auto properties=new SystemProperties();
        properties->setParent(&app);
        QObject::connect(properties,&SystemProperties::localCheckReady,&app,[properties](){
            QJsonArray displays;
            for(int i=0;i<64;i++){
                auto res=properties->getNativeResolution(i);
                if(res.isEmpty())break;
                auto area=properties->getSafeAreaResolution(i);
                displays.append(QJsonObject{{"width",res.width()},{"height",res.height()},{"hz",properties->getRefreshRate(i)},
                    {"safeWidth",area.width()},{"safeHeight",area.height()}});
            }
            auto limit=properties->property("maximumResolution").toSize();
            send({{"event","hardware"},{"screens",displays},{"arch",properties->property("friendlyNativeArchName").toString()},
                {"accelerated",properties->property("hasHardwareAcceleration").toBool()},
                {"fullscreen",properties->property("rendererAlwaysFullScreen").toBool()},
                {"maxWidth",limit.width()},{"maxHeight",limit.height()},{"hdr",properties->property("supportsHdr").toBool()},
                {"unmapped",properties->property("unmappedGamepads").toString()}});
            done();
        });
        QTimer::singleShot(0,&app,[properties](){
            properties->startAsyncLoad();
            if(!properties->isQueryRunning())fail("无法初始化本机显示设备。");
        });
        return;
    }
    auto prefs=StreamingPreferences::get();
    if(verb=="pads"||verb=="map"||verb=="unmap"){
        QTimer::singleShot(0,&app,[=]{pads(verb);});return;
    }
    // Parse before creating any workers. Qt's CLI help exits synchronously.
    ListCommandLineParser listParser;
    PairCommandLineParser pairParser;
    QuitCommandLineParser quitParser;
    StreamCommandLineParser streamParser;
    switch(action){
        case GlobalCommandLineParser::ListRequested:listParser.parse(app.arguments());break;
        case GlobalCommandLineParser::PairRequested:pairParser.parse(app.arguments());break;
        case GlobalCommandLineParser::QuitRequested:quitParser.parse(app.arguments());break;
        case GlobalCommandLineParser::StreamRequested:streamParser.parse(app.arguments(),prefs);break;
        default:break;
    }
    auto manager=new ComputerManager(prefs);
    manager->setParent(&app);
    auto timer=new QTimer(&app);
    QObject::connect(timer,&QTimer::timeout,&app,[=](){
        if(stopRequested()){
            timer->stop();
            if(Session::get())Session::get()->interrupt();
            else{event("cancelled");done(4);}
        }
    });
    timer->start(130);
    if(action==GlobalCommandLineParser::NormalStartRequested){
        auto report=[=](){
            QJsonArray hosts;
            for(auto h:manager->getComputers())hosts.append(hostInfo(h));
            send({{"event","library"},{"hosts",hosts},{"auto",prefs->enableMdns}});
            done();
        };
        if(verb=="discover"){
            prefs->enableMdns=true;
            manager->startPolling();
            QTimer::singleShot(5000,&app,[=](){manager->stopPollingAsync();report();});
        }else if(verb=="library")QTimer::singleShot(0,&app,report);
        else if(verb=="forget"||verb=="wake"||verb=="rename"||verb=="appPref"){
            QTimer::singleShot(0,&app,[=](){
                const auto uuid=qEnvironmentVariable("MOONLINK_HOST_ID");
                for(auto h:manager->getComputers()){
                    if(h->uuid!=uuid||uuid.isEmpty())continue;
                    if(verb=="wake"&&!h->wake()){fail("缺少唤醒地址或无法发送唤醒包");return;}
                    if(verb=="rename"){
                        QString name=qEnvironmentVariable("MOONLINK_NAME").trimmed().left(64);
                        if(name.isEmpty()){fail("设备名称不能为空");return;}
                        manager->renameHost(h,name);
                    }
                    if(verb=="appPref"){
                        int id=qEnvironmentVariableIntValue("MOONLINK_APP_ID");
                        QString op=qEnvironmentVariable("MOONLINK_APP_ACTION");
                        {
                            QWriteLocker guard(&h->lock);
                            auto it=std::find_if(h->appList.begin(),h->appList.end(),[id](const NvApp& a){return a.id==id;});
                            if(id<=0||it==h->appList.end()){fail("应用列表已更新，请刷新后再操作");return;}
                            if(op=="direct"){
                                for(auto& a:h->appList)a.directLaunch=a.id==id;
                                it->hidden=false;
                            }else if(op=="clear")it->directLaunch=false;
                            else if(op=="hide"){it->hidden=true;it->directLaunch=false;}
                            else if(op=="show")it->hidden=false;
                            else{fail("应用操作无效");return;}
                        }
                        manager->clientSideAttributeUpdated(h);
                    }
                    if(verb=="forget")manager->deleteHost(h);
                    event("saved");done();return;
                }
                fail("找不到对应的已保存设备");
            });
        }else QTimer::singleShot(0,&app,[]{event("ready","请从月桥远程启动串流");done();});
        return;
    }
    if(action==GlobalCommandLineParser::ListRequested){
        auto& parser=listParser;
        auto l=new CliListApps::Launcher(parser.getHost(),parser,&app);
        QTimer::singleShot(0,&app,[=]{l->execute(manager);});return;
    }
    if(action==GlobalCommandLineParser::PairRequested){
        auto& parser=pairParser;
        auto l=new CliPair::Launcher(parser.getHost(),parser.getPredefinedPin(),&app);
        QObject::connect(l,&CliPair::Launcher::searchingComputer,&app,[]{event("searching","正在查找主机");});
        QObject::connect(l,&CliPair::Launcher::pairing,&app,[](QString host,QString pin){
            send({{"event","pin"},{"host",host},{"pin",pin}});
        });
        QObject::connect(l,&CliPair::Launcher::success,&app,[]{event("paired","已完成配对");done();});
        QObject::connect(l,&CliPair::Launcher::failed,&app,&fail);
        QTimer::singleShot(0,&app,[=]{l->execute(manager);});return;
    }
    if(action==GlobalCommandLineParser::QuitRequested){
        auto& parser=quitParser;
        auto l=new CliQuitStream::Launcher(parser.getHost(),&app);
        QObject::connect(l,&CliQuitStream::Launcher::searchingComputer,&app,[]{event("searching","正在查找主机");});
        QObject::connect(l,&CliQuitStream::Launcher::quittingApp,&app,[]{event("quitting","正在退出主机上的应用");});
        QObject::connect(l,&CliQuitStream::Launcher::failed,&app,&fail);
        QTimer::singleShot(0,&app,[=]{l->execute(manager);});return;
    }
    auto& parser=streamParser;
    auto l=new CliStartStream::Launcher(parser.getHost(),parser.getAppName(),prefs,&app);
    QObject::connect(l,&CliStartStream::Launcher::searchingComputer,&app,[]{event("searching","正在连接主机");});
    QObject::connect(l,&CliStartStream::Launcher::searchingApp,&app,[]{event("apps","正在读取应用");});
    QObject::connect(l,&CliStartStream::Launcher::failed,&app,&fail);
    QObject::connect(l,&CliStartStream::Launcher::appQuitRequired,&app,[=](QString name){
        if(!name.isEmpty()&&name==qEnvironmentVariable("MOONLINK_REPLACE_APP"))l->quitRunningApp();
        else{event("conflict",name);done(3);}
    });
    QObject::connect(l,&CliStartStream::Launcher::sessionCreated,&app,[=,&app](QString name,Session* s){
        event("initializing",name);
        auto anchor=new QWindow();
        QObject::connect(&app,&QGuiApplication::aboutToQuit,anchor,[anchor]{delete anchor;});
        int x=qEnvironmentVariableIntValue("MOONLINK_X"),y=qEnvironmentVariableIntValue("MOONLINK_Y");
        if(auto screen=QGuiApplication::screenAt(QPoint(x,y)))anchor->setScreen(screen);
        QObject::connect(s,&Session::stageStarting,&app,[](QString stage){event("stage",stage);});
        QObject::connect(s,&Session::stageFailed,&app,[](QString stage,int code,QString ports){
            event("error",QString("连接阶段 %1 失败（%2）%3").arg(stage).arg(code).arg(ports.isEmpty()?QString():"，请检查端口 "+ports));
        });
        QObject::connect(s,&Session::displayLaunchError,&app,[](QString msg){event("error",msg);});
        QObject::connect(s,&Session::connectionStarted,&app,[]{event("connected");});
        QObject::connect(s,&Session::quitStarting,&app,[]{event("quitting","正在关闭主机应用");});
        QObject::connect(s,&Session::sessionFinished,&app,[s](int ports){
            send({{"event","finished"},{"ports",ports},{"exitClient",s->shouldExitClient()}});
        });
        QObject::connect(s,&Session::readyForDeletion,&app,[s]{s->deleteLater();done();});
        QTimer::singleShot(0,&app,[=](){
            if(!s->initialize(anchor)){s->deleteLater();event("failed","初始化串流失败");done(2);return;}
            auto warnings=s->property("launchWarnings").toStringList();
            for(auto w:warnings)event("warning",w);
            QTimer::singleShot(warnings.isEmpty()?0:1700,s,[=](){s->start();});
        });
    });
    QTimer::singleShot(0,&app,[=]{l->execute(manager);});
}
}
