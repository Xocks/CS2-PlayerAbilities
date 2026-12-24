using System;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Player=CounterStrikeSharp.API.Core.CCSPlayerController;
using Pawn=CounterStrikeSharp.API.Core.CCSPlayerPawn;

[assembly:System.Reflection.AssemblyVersion("0.5.1.0")]

public sealed partial class PlayerAbilities:BasePlugin {
    public override string ModuleName=>"私人服 · 玩家能力";
    public override string ModuleVersion=>"0.5.1";
    [Flags] enum Skill { Aim=1, Flash=2, Jump=4, Speed=8, Air=16, Recoil=32, Outline=64,
        Trigger=256, Radar=512, SmokeSight=1024, HeadLock=2048, ColorSight=4096, Health=8192, Edge=16384, Spin=32768, Third=65536 }
    const int allowed=131071 & ~128;
    readonly Dictionary<int,uint> lockedPawn=new();
    record Grant(int mask,int speed);
    record Change(string steam,int slot,int uid,int mask,int speed,bool remember,int version);
    Dictionary<ulong,Grant> saved=new();
    readonly Dictionary<int,(ulong id,int uid,Grant grant)> temporary=new();
    readonly Dictionary<int,(ulong id,int uid,Grant grant)> active=new();
    string FileAt(string name)=>Path.Combine(ModuleDirectory,name+".json");
    void Write(string name,object data){
        string file=FileAt(name);
        File.WriteAllText(file+".tmp",JsonSerializer.Serialize(data));
        File.Move(file+".tmp",file,true);
    }
    static ulong Id(Player p)=>p.IsValid&&!p.IsBot&&!p.IsHLTV&&p.Connected==PlayerConnectedState.Connected&&
        p.AuthorizedSteamID?.SteamId64==p.SteamID?p.SteamID:0;
    static bool Valid(Grant g)=>g.mask>0&&(g.mask&~allowed)==0&&g.speed>=110&&g.speed<=200;
    public override void Load(bool hotReload){
        if(File.Exists(FileAt("grants"))){
            saved=JsonSerializer.Deserialize<Dictionary<ulong,Grant>>(File.ReadAllText(FileAt("grants")))??new();
            // Retire the old accuracy flag without granting any new skill.
            foreach(var (id,g) in new Dictionary<ulong,Grant>(saved)){
                if(g.mask==128)saved.Remove(id);
                else if((g.mask&128)!=0)saved[id]=g with {mask=g.mask&~128};
            }
            foreach(var g in saved.Values)if(!Valid(g))throw new InvalidDataException("Invalid ability grant");
        }
        AddCommand("private_abilities","Local player settings",Manage);
        AddCommand("css_hvh","Personal ability toggles",(p,_)=>{if(p!=null)OpenSkills(p);});
        AddCommand("css_hvhcam","Toggle granted third person view",(p,_)=>{
            if(p==null||Id(p)==0||p.UserId is not int uid)return;
            int bit=(int)Skill.Third;
            if(Permission(p,p.SteamID,uid) is not {} g||(g.mask&bit)==0){
                p.PrintToChat(" [技能] 请先让房主授权第三人称。");return;
            }
            int off=paused[p.Slot]=(paused.GetValueOrDefault(p.Slot)^bit)&g.mask;
            if((off&bit)!=0)StopCamera(p.Slot);
            Refresh();
            p.PrintToChat((off&bit)==0?" [技能] 第三人称已开启":" [技能] 已切回第一人称");
        });
        InitExtras();
        AddTimer(0.5f,PollPanel,CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        RegisterListener<Listeners.OnClientDisconnect>(slot=>{active.Remove(slot);temporary.Remove(slot);paused.Remove(slot);ClearSlot(slot);DropVisuals(slot);});
        RegisterEventHandler<EventPlayerDeath>((ev,_)=>{
            if(ev.Userid is {IsValid:true} p)DropVisuals(p.Slot);
            return HookResult.Continue;
        },HookMode.Post);
        RegisterEventHandler<EventPlayerSpawn>((ev,_)=>{
            if(ev.Userid is {IsValid:true} p)DropVisuals(p.Slot);
            return HookResult.Continue;
        },HookMode.Post);
        RegisterListener<Listeners.OnMapStart>(_=>{panelSession=Guid.NewGuid().ToString("N");active.Clear();temporary.Clear();paused.Clear();outlines.Clear();ResetExtras();});
        RegisterListener<Listeners.OnMapEnd>(()=>{ClearViews();spins.Clear();ClearProps();});
        RegisterListener<Listeners.CheckTransmit>(Filter);
        AddTimer(0.25f,SyncProps,CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        AddTimer(1f,Refresh,CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        RegisterListener<Listeners.OnTick>(Tick);
    }
    void Refresh(){
        active.Clear();
        if(saved.Count==0&&temporary.Count==0)return;
        foreach(var p in Utilities.GetPlayers()){
            ulong id=Id(p);
            if(id==0||p.UserId is not int uid)continue;
            var g=Permission(p,id,uid);
            if(g==null)continue;
            int mask=g.mask&~paused.GetValueOrDefault(p.Slot);
            if(mask!=0)active[p.Slot]=(id,uid,g with {mask=mask});
        }
    }
    void Manage(Player? caller,CommandInfo cmd){
        if(caller!=null||cmd.ArgCount!=2||!Guid.TryParseExact(cmd.GetArg(1),"N",out var guid))return;
        string key=guid.ToString("N");
        try{
            Reply(key,JsonSerializer.Deserialize<Change>(File.ReadAllText(FileAt("request-"+key))));
        }catch(Exception){PanelError(key);}
    }
    // Local tools publish a complete file by rename. Never execute commands from disk.
    string panelSession=Guid.NewGuid().ToString("N");
    record PanelRequest(Guid key,long expires,string session,Change? change);
    void PollPanel(){
        string path=FileAt("panel-request");
        if(!File.Exists(path))return;
        string? key=null;
        try{
            if(new FileInfo(path).Length>4096){File.Delete(path);return;}
            var req=JsonSerializer.Deserialize<PanelRequest>(File.ReadAllText(path));
            File.Delete(path);
            long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if(req==null||req.expires<now||req.expires>now+6000)return;
            key=req.key.ToString("N");
            if(req.change!=null&&req.session!=panelSession){
                Write("reply-"+key,new {error="服务器已换图或重启，请刷新名单"});
                return;
            }
            Reply(key,req.change);
        }catch(Exception){
            if(key!=null)PanelError(key);
            else try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    void PanelError(string key){
        try{Write("reply-"+key,new {error="读写授权失败，请检查文件权限并刷新"});}catch(Exception){}
    }
    void Reply(string key,Change? req){
        string result="reply-"+key;
        try{

            if(req!=null){
                if(req.version!=4){Write(result,new {error="请加载新版管理服务后再设置技能"});return;}
                var g=new Grant(req.mask,req.speed);
                var p=req.slot>=0&&req.slot<64?Utilities.GetPlayerFromSlot(req.slot):null;
                if(p==null||Id(p)==0||Id(p).ToString()!=req.steam||p.UserId!=req.uid||req.mask!=0&&!Valid(g)){
                    Write(result,new {error="玩家已变化或参数错误，请刷新名单"});return;
                }
                var next=new Dictionary<ulong,Grant>(saved);
                if(req.remember&&req.mask!=0)next[p.SteamID]=g;
                else next.Remove(p.SteamID);
                Write("grants",next);
                saved=next;
                paused.Remove(p.Slot);
                ClearSlot(p.Slot);
                temporary.Remove(p.Slot);
                if(!req.remember&&req.mask!=0)temporary[p.Slot]=(p.SteamID,req.uid,g);
            }
            Refresh();
            var rows=new List<object>();
            foreach(var p in Utilities.GetPlayers()){
                ulong id=Id(p);
                if(id==0||p.UserId is not int uid)continue;
                var g=Permission(p,id,uid)??new Grant(0,150);
                rows.Add(new {steam=id.ToString(),slot=p.Slot,uid,name=p.PlayerName,team=p.TeamNum,g.mask,g.speed,enabled=g.mask&~paused.GetValueOrDefault(p.Slot),remember=saved.ContainsKey(id)});
            }
            Write(result,new {rows,version=4,session=panelSession});
        }catch(Exception){Write(result,new {error="无法读取或保存技能，请刷新核对"});}
    }
    record Outline(Pawn body,CDynamicProp relay,CDynamicProp glow,string model,uint pawnId){
        public bool bound;
        public readonly Dictionary<int,CDynamicProp> greens=new();
    }
    readonly Dictionary<int,Outline> outlines=new();
    static string? Model(Pawn b)=>b.CBodyComponent?.SceneNode?.GetSkeletonInstance()?.ModelState.ModelName;
    void DropOutline(int slot){
        visiblePairs.RemoveWhere(pair=>pair.target==slot||pair.viewer==slot);
        smokePairs.RemoveWhere(pair=>pair.target==slot||pair.viewer==slot);
        if(outlines.Remove(slot,out var old))Remove(old);
    }
    static void Remove(Outline entry){
        foreach(var g in entry.greens.Values)if(g.IsValid)g.Remove();
        entry.greens.Clear();
        if(entry.glow.IsValid)entry.glow.Remove();
        if(entry.relay.IsValid)entry.relay.Remove();
    }
    void ClearProps(){
        foreach(var entry in outlines.Values)Remove(entry);
        outlines.Clear();
    }
    public override void Unload(bool hotReload){ClearViews();ResetMotion();ClearProps();ResetExtras();}
    bool Viewer(Player? p,Skill skill=Skill.Outline)=>p!=null&&p.IsValid&&p.TeamNum>=2&&p.PawnIsAlive&&
        active.TryGetValue(p.Slot,out var a)&&a.id==p.SteamID&&a.uid==p.UserId&&(a.grant.mask&(int)skill)!=0;
    void Filter(CCheckTransmitInfoList list){
        if(outlines.Count==0&&frames.Count==0&&cameras.Count==0)return;
        foreach(var (info,viewer) in list){
            FilterViews(info,viewer);
            bool color=Viewer(viewer,Skill.ColorSight);
            bool show=color||Viewer(viewer);
            bool smoke=!show&&Viewer(viewer,Skill.SmokeSight);
            foreach(var (target,e) in outlines){
                
                bool eligible=e.bound&&(show||smoke&&smokePairs.Contains((viewer!.Slot,target)))&&e.relay.IsValid&&e.glow.IsValid&&
                    e.body.IsValid&&e.body.Health>0&&e.body.TeamNum>=2&&e.body.TeamNum!=viewer!.TeamNum;
                bool green=false;
                foreach(var (slot,g) in e.greens){
                    if(!g.IsValid)continue;
                    if(eligible&&color&&slot==viewer!.Slot&&visiblePairs.Contains((slot,target))){
                        info.TransmitEntities.Add(g);
                        green=true;
                    }else info.TransmitEntities.Remove(g);
                }
                if(eligible){
                    info.TransmitEntities.Add(e.body);
                    info.TransmitEntities.Add(e.relay);
                    if(green)info.TransmitEntities.Remove(e.glow);
                    else info.TransmitEntities.Add(e.glow);
                }else{
                    if(e.glow.IsValid)info.TransmitEntities.Remove(e.glow);
                    if(e.relay.IsValid)info.TransmitEntities.Remove(e.relay);
                }
            }
        }
    }
    static CDynamicProp MakeProp(string model,Pawn body,bool visible){
        var prop=Utilities.CreateEntityByName<CDynamicProp>("prop_dynamic")??throw new InvalidOperationException();
        try{
            prop.Spawnflags=256;
            prop.SetModel(model);
            prop.Render=System.Drawing.Color.FromArgb(visible?1:0,0,0,0);
            prop.RenderMode=visible?RenderMode_t.kRenderTransAlpha:RenderMode_t.kRenderNone;
            prop.Collision.SolidType=SolidType_t.SOLID_NONE;
            prop.DispatchSpawn();
            if(body.AbsOrigin is {} origin)prop.Teleport(origin,body.AbsRotation,null);
            return prop;
        }catch{if(prop.IsValid)prop.Remove();throw;}
    }
    void BindOutline(int slot,Outline e){
        if(!outlines.TryGetValue(slot,out var current)||!ReferenceEquals(current,e))return;
        var owner=Utilities.GetPlayerFromSlot(slot);
        if(owner==null||!owner.IsValid||!owner.PawnIsAlive||owner.PlayerPawn.Raw!=e.pawnId||
           !e.body.IsValid||!e.relay.IsValid||!e.glow.IsValid||Model(e.body)!=e.model){
            DropOutline(slot);return;
        }
        // Bind after both props have spawned, with no world-space offset.
        e.relay.AcceptInput("FollowEntity",e.body,e.relay,"!activator");
        e.glow.AcceptInput("FollowEntity",e.relay,e.glow,"!activator");

        e.bound=true;
    }
    void SyncProps(){
        if(active.Count==0&&outlines.Count==0)return;
        int teams=0;
        foreach(int slot in active.Keys){
            var p=Utilities.GetPlayerFromSlot(slot);
            if(Viewer(p,Skill.Outline|Skill.ColorSight)||Viewer(p,Skill.SmokeSight)&&smokes.Count>0)teams|=1<<p!.TeamNum;
        }
        if(teams==0){ClearProps();return;}
        var wanted=new Dictionary<int,(Pawn body,uint id,string model)>();
        foreach(var p in Utilities.GetPlayers()){
            if(!p.IsValid||!p.PawnIsAlive||p.TeamNum<2||(teams&~(1<<p.TeamNum))==0)continue;
            if(p.PlayerPawn.Value is {IsValid:true} b&&Model(b) is {Length:>0} name)
                wanted[p.Slot]=(b,p.PlayerPawn.Raw,name);
        }
        foreach(var (slot,e) in outlines){
            if(wanted.TryGetValue(slot,out var t)&&e.body.IsValid&&e.pawnId==t.id&&e.model==t.model&&e.glow.IsValid&&e.relay.IsValid)continue;
            DropOutline(slot);
        }
        foreach(var (slot,t) in wanted){
            if(outlines.ContainsKey(slot))continue;
            var (b,id,model)=t;
            CDynamicProp? relay=null,glow=null;
            try{
                relay=MakeProp(model,b,false);
                glow=MakeProp(model,b,true);
                glow.Glow.GlowType=3;
                glow.Glow.GlowRange=6000;
                glow.Glow.GlowColorOverride=System.Drawing.Color.Red;
                glow.Glow.Glowing=true;
                var entry=new Outline(b,relay,glow,model,id);
                outlines.Add(slot,entry);
                Server.NextFrame(()=>BindOutline(slot,entry));
            }catch{

                if(glow!=null&&glow.IsValid)glow.Remove();
                if(relay!=null&&relay.IsValid)relay.Remove();
                outlines.Remove(slot);
            }
        }
    }
    void Tick(){
        UpdateViews();
        RestoreStoppedSpins();
        List<Player>? candidates=null;
        foreach(var (slot,a) in active){
            var p=Utilities.GetPlayerFromSlot(slot);
            if(p==null||!p.IsValid||p.SteamID!=a.id||p.UserId!=a.uid||!p.PawnIsAlive||p.TeamNum<2){lockedPawn.Remove(slot);continue;}
            var b=p.PlayerPawn.Value;
            if(b==null||!b.IsValid)continue;
            Skill s=(Skill)a.grant.mask;
            if(s.HasFlag(Skill.Spin))SpinBody(p,b);
            if(s.HasFlag(Skill.Flash)&&b.FlashDuration>0){
                b.FlashDuration=0;b.BlindUntilTime=0;
                Utilities.SetStateChanged(b,"CCSPlayerPawnBase","m_flFlashDuration");
            }
            if(s.HasFlag(Skill.Recoil)&&b.AimPunchServices is {} punch){
                var angle=punch.PredictableBaseAngle;
                var vel=punch.PredictableBaseAngleVel;
                angle.X=angle.Y=angle.Z=vel.X=vel.Y=vel.Z=0;
            }
            if(s.HasFlag(Skill.HeadLock))LockHead(p,b,candidates??=Utilities.GetPlayers());
            else if(s.HasFlag(Skill.Aim)&&(Server.TickCount&1)==0)Aim(p,b,candidates??=Utilities.GetPlayers());
            if(s.HasFlag(Skill.Trigger))Trigger(p,b);
            if((s&(Skill.Jump|Skill.Speed|Skill.Air|Skill.Edge))!=0)Move(p,b,s,a.grant.speed);
        }
    }
    void Move(Player p,Pawn b,Skill s,int speed){
        if(b.MoveType!=MoveType_t.MOVETYPE_WALK||((uint)b.Flags&32)!=0||b.WaterLevel>0.5f)return;
        bool ground=(b.Flags&1)!=0;
        var v=b.AbsVelocity;
        float x=v.X,y=v.Y,z=v.Z,len=MathF.Sqrt(x*x+y*y);
        bool jump=ground&&s.HasFlag(Skill.Jump)&&(p.Buttons&PlayerButtons.Jump)!=0&&z<=1;
        if(s.HasFlag(Skill.Edge)&&EdgeJump(p,b,ground,len,z))jump=true;
        if(jump)z=302;
        if(ground&&s.HasFlag(Skill.Speed)&&len>90&&(p.Buttons&(PlayerButtons.Forward|PlayerButtons.Back|PlayerButtons.Moveleft|PlayerButtons.Moveright))!=0){
            float limit=250f*speed/100;
            if(len<limit){float k=MathF.Min(limit,len+24)/len;x*=k;y*=k;}
        }
        if(!ground&&s.HasFlag(Skill.Air)&&len<460&&b.MovementServices is {} m){
            float f=m.ForwardMove,l=m.LeftMove,n=MathF.Sqrt(f*f+l*l);
            if(n>0.01f){
                float yaw=b.EyeAngles.Y*MathF.PI/180;
                x+=8*(f*MathF.Cos(yaw)-l*MathF.Sin(yaw))/n;
                y+=8*(f*MathF.Sin(yaw)+l*MathF.Cos(yaw))/n;
            }
        }
        if(jump||x!=v.X||y!=v.Y)b.Teleport(null,null,new Vector(x,y,z));
    }
    void LockHead(Player p,Pawn b,List<Player> players){
        if(b.AbsOrigin==null)return;
        var origin=Eye(b);
        var start=Vec(origin);
        bool keep=lockedPawn.TryGetValue(p.Slot,out uint prior);
        float best=float.PositiveInfinity;
        QAngle? angles=null;
        uint selected=0;
        // Check the current target first. Scan the full circle only after losing it.
        for(int pass=keep?0:1;pass<2&&angles==null;pass++){
            foreach(var enemy in players){
                if(!enemy.IsValid||!enemy.PawnIsAlive||enemy.TeamNum<2||enemy.TeamNum==p.TeamNum)continue;
                uint id=enemy.PlayerPawn.Raw;
                if((pass==0)!=(keep&&id==prior))continue;
                if(enemy.PlayerPawn.Value is not {IsValid:true} target||target.Health<=0||target.AbsOrigin==null)continue;
                var head=Eye(target);
                var d=head-origin;
                float flat=MathF.Sqrt(d.X*d.X+d.Y*d.Y);
                if(flat<0.01f)continue;
                float yaw=MathF.Atan2(d.Y,d.X)*180/MathF.PI;
                float pitch=-MathF.Atan2(d.Z,flat)*180/MathF.PI;
                float dy=MathF.IEEERemainder(yaw-b.EyeAngles.Y,360),dp=pitch-b.EyeAngles.X;
                float score=dy*dy+dp*dp;
                if(score>=best)continue;
                // Sample at standing/crouching eye height. Never fall back to torso aim.
                for(int i=0;i<3;i++){
                    var point=head;
                    point.Z+=i==0?0:i==1?2:-2;
                    var hit=Trace.TraceEndShape(start,Vec(point),b,sight);
                    if(hit.HitEntity()?.Index!=target.Index)continue;
                    pitch=-MathF.Atan2(point.Z-origin.Z,flat)*180/MathF.PI;
                    if(MathF.Abs(pitch)>89)continue;
                    selected=id;best=score;angles=new QAngle(pitch,yaw,0);
                    break;
                }
            }
        }
        if(angles==null){lockedPawn.Remove(p.Slot);return;}
        lockedPawn[p.Slot]=selected;
        b.Teleport(null,angles,null);
    }
    static void Aim(Player p,Pawn b,List<Player> candidates){
        if(b.AbsOrigin is not {} o)return;
        var start=new Vector(o.X,o.Y,o.Z+b.ViewOffset.Z);
        float best=12*12;
        QAngle? chosen=null;
        foreach(var enemy in candidates){
            if(!enemy.IsValid||!enemy.PawnIsAlive||enemy.TeamNum<2||enemy.TeamNum==p.TeamNum)continue;
            var target=enemy.PlayerPawn.Value;
            if(target==null||!target.IsValid||target.AbsOrigin is not {} pos)continue;
            var end=new Vector(pos.X,pos.Y,pos.Z+target.ViewOffset.Z-2);
            float x=end.X-start.X,y=end.Y-start.Y,z=end.Z-start.Z;
            float pitch=-MathF.Atan2(z,MathF.Sqrt(x*x+y*y))*180/MathF.PI,yaw=MathF.Atan2(y,x)*180/MathF.PI;
            float dp=pitch-b.EyeAngles.X,dy=MathF.IEEERemainder(yaw-b.EyeAngles.Y,360);
            float score=dp*dp+dy*dy;
            if(score>=best||pitch < -89||pitch>89)continue;
            var hit=Trace.TraceEndShape(start,end,b,new TraceOptions{InteractsWith=Contents.Solid|Contents.Window|Contents.Player|Contents.Hitbox|Contents.WorldGeometry|Contents.PhysicsProp});
            if(hit.HitEntity()?.Index!=target.Index)continue;
            best=score;chosen=new QAngle(pitch,yaw,0);
        }
        if(chosen!=null)b.Teleport(null,chosen,null);
    }
}
