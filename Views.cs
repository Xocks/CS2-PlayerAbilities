using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Player=CounterStrikeSharp.API.Core.CCSPlayerController;
using Pawn=CounterStrikeSharp.API.Core.CCSPlayerPawn;
using V=System.Numerics.Vector3;

public sealed partial class PlayerAbilities {
    static readonly TraceOptions walls=new(){InteractsWith=Masks.ShotBrushOnly|Contents.WorldGeometry|Contents.StaticLevel|Contents.Window|Contents.BlockLos|Contents.PhysicsProp|Contents.CsgoOpaque};
    bool OpenRay(V from,V point,Pawn owner,Pawn target,bool throughSmoke){
        if(CrossSmoke(from,point)!=throughSmoke)return false;
        var a=Vec(from);var b=Vec(point);
        var wall=Trace.TraceEndShape(a,b,owner,walls);
        if(wall.IsAllSolid||wall.Fraction<0.9999f)return false;
        var hit=Trace.TraceEndShape(a,b,owner,sight);
        return !hit.IsAllSolid&&hit.HitEntity()?.Index==target.Index;
    }
    void SyncGreen(){
        foreach(var (slot,e) in outlines){
            bool needed=e.bound&&e.body.IsValid&&e.relay.IsValid&&visiblePairs.Any(pair=>pair.target==slot);
            if(!needed){
                if(e.green?.IsValid==true)e.green.Remove();
                e.green=null;continue;
            }
            if(e.green?.IsValid==true)continue;
            try{
                var g=e.green=MakeProp(e.model,e.body,true);
                g.Glow.GlowType=3;g.Glow.GlowRange=6000;
                g.Glow.GlowColorOverride=Color.Lime;g.Glow.Glowing=true;
                g.AcceptInput("FollowEntity",e.relay,g,"!activator");
            }catch{
                if(e.green?.IsValid==true)e.green.Remove();
                e.green=null;
            }
        }
    }
    record Camera(Pawn body,uint pawnId,CDynamicProp prop,uint original,uint handle);
    readonly Dictionary<int,Camera> cameras=new();
    static void SetView(Pawn b,uint handle){
        if(!b.IsValid||b.CameraServices is not {} service)return;
        service.ViewEntity.Raw=handle;
        Utilities.SetStateChanged(b,"CBasePlayerPawn","m_pCameraServices");
    }
    void StopCamera(int slot){
        if(!cameras.Remove(slot,out var cam))return;
        if(cam.body.IsValid&&cam.body.CameraServices?.ViewEntity.Raw==cam.handle)SetView(cam.body,cam.original);
        if(cam.prop.IsValid)cam.prop.Remove();
    }
    static readonly Vector camMin=new(-4,-4,-4),camMax=new(4,4,4);
    void Follow(Player p,Pawn b){
        if(b.CameraServices is not {} svc||b.AbsOrigin==null)return;
        if(!cameras.TryGetValue(p.Slot,out var cam)){
            if(svc.ViewEntity.IsValid)return; // Respect map cameras and observers.
            var prop=Utilities.CreateEntityByName<CDynamicProp>("prop_dynamic");
            if(prop==null)return;
            try{
                prop.Spawnflags=256;
                prop.RenderMode=RenderMode_t.kRenderNone;
                prop.Collision.SolidType=SolidType_t.SOLID_NONE;
                prop.DispatchSpawn();
                cam=new Camera(b,p.PlayerPawn.Raw,prop,svc.ViewEntity.Raw,prop.EntityHandle.Raw);
                cameras[p.Slot]=cam;
            }catch{if(prop.IsValid)prop.Remove();return;}
        }
        var eye=Eye(b);
        var angle=b.EyeAngles;
        float yaw=angle.Y*MathF.PI/180,pitch=angle.X*MathF.PI/180;
        V forward=new(MathF.Cos(pitch)*MathF.Cos(yaw),MathF.Cos(pitch)*MathF.Sin(yaw),-MathF.Sin(pitch));
        V offset=-forward*112+new V(0,0,12);
        var trace=Trace.TraceHullShape(Vec(eye),Vec(eye+offset),camMin,camMax,b,walls);
        float k=trace.IsAllSolid?0:Math.Clamp(trace.Fraction-0.035f,0,1);
        cam.prop.Teleport(Vec(eye+offset*k),new QAngle(angle.X,angle.Y,0),null);
        if(svc.ViewEntity.Raw!=cam.handle)SetView(b,cam.handle);
    }
    sealed class Frame {
        public readonly List<CBeam> lines=new();
        public CPointWorldText? title;
        public uint viewerId,targetId;
        public string last="";
        public int tint=-1;
        public void Remove(){
            if(title?.IsValid==true)title.Remove();
            foreach(var line in lines)if(line.IsValid)line.Remove();
        }
    }
    readonly Dictionary<(int viewer,int target),Frame> frames=new();
    static Frame? SpawnFrame(uint viewer,uint target){
        var f=new Frame{viewerId=viewer,targetId=target};
        try{
            for(int i=0;i<6;i++){
                var beam=Utilities.CreateEntityByName<CBeam>("beam")??throw new InvalidOperationException();
                f.lines.Add(beam);
                beam.Width=beam.EndWidth=i<4?0.55f:i==4?2.4f:1.65f;
                beam.Render=i<4?Color.FromArgb(210,230,240,255):i==4?Color.Black:Color.Lime;
                beam.DispatchSpawn();
            }
            var text=f.title=Utilities.CreateEntityByName<CPointWorldText>("point_worldtext")??throw new InvalidOperationException();
            text.Enabled=true;text.Fullbright=true;text.FontSize=28;text.WorldUnitsPerPx=0.18f;
            text.FontName="Arial";text.Color=Color.White;text.MessageText=" ";
            text.JustifyHorizontal=PointWorldTextJustifyHorizontal_t.POINT_WORLD_TEXT_JUSTIFY_HORIZONTAL_CENTER;
            text.JustifyVertical=PointWorldTextJustifyVertical_t.POINT_WORLD_TEXT_JUSTIFY_VERTICAL_CENTER;
            text.ReorientMode=PointWorldTextReorientMode_t.POINT_WORLD_TEXT_REORIENT_AROUND_UP;
            text.DispatchSpawn();
            return f;
        }catch{f.Remove();return null;}
    }
    static void Line(CBeam line,V a,V b){
        line.EndPos.X=b.X;line.EndPos.Y=b.Y;line.EndPos.Z=b.Z;
        line.Teleport(Vec(a),null,null);
        Utilities.SetStateChanged(line,"CBeam","m_vecEndPos");
    }
    static void Draw(Frame frame,V eye,Player enemy,Pawn body){
        var o=body.AbsOrigin!;
        V foot=new(o.X,o.Y,o.Z+1);
        V dir=eye-foot;dir.Z=0;
        if(dir.LengthSquared()<0.01f)return;
        dir=V.Normalize(dir);
        V side=new(-dir.Y,dir.X,0);
        V top=new(0,0,Math.Clamp(body.ViewOffset.Z+9,40,80));
        V left=foot-side*17,right=foot+side*17;
        var l=frame.lines;
        Line(l[0],left,right);Line(l[1],right,right+top);Line(l[2],right+top,left+top);Line(l[3],left+top,left);
        float ratio=Math.Clamp(body.Health/(float)(body.MaxHealth>0?body.MaxHealth:100),0.01f,1f);
        V bar=left-side*4;
        Line(l[4],bar,bar+top);
        bar+=dir*0.6f;
        Line(l[5],bar,bar+top*ratio);
        int tint=ratio<=0.3f?0:ratio<=0.65f?1:2;
        if(frame.tint!=tint){
            l[5].Render=tint==0?Color.Red:tint==1?Color.Gold:Color.Lime;
            Utilities.SetStateChanged(l[5],"CBaseModelEntity","m_clrRender");
            frame.tint=tint;
        }
        var name=enemy.PlayerName.Replace('\n',' ').Replace('\r',' ');
        if(name.Length>16)name=name.Substring(0,char.IsHighSurrogate(name[15])?15:16);
        string label=name+"  "+body.Health+" HP";
        var text=frame.title!;
        if(frame.last!=label){
            text.AcceptInput("SetMessage",null,null,label);frame.last=label;
        }
        text.Teleport(Vec(foot+top+new V(0,0,6)),new QAngle(0,MathF.Atan2(dir.Y,dir.X)*180/MathF.PI+90,90),null);
    }
    void FilterViews(CCheckTransmitInfo info,Player? viewer){
        bool health=Viewer(viewer,Skill.Health);
        foreach(var (owner,cam) in cameras){
            if(!cam.prop.IsValid)continue;
            if(viewer?.Slot==owner&&Viewer(viewer,Skill.Third)){
                info.TransmitEntities.Add(cam.prop);
                if(cam.body.IsValid)info.TransmitEntities.Add(cam.body);
            }else info.TransmitEntities.Remove(cam.prop);
        }
        foreach(var (pair,f) in frames){
            bool show=health&&viewer!.Slot==pair.viewer&&viewer.PlayerPawn.Raw==f.viewerId;
            foreach(var l in f.lines)if(l.IsValid){
                if(show)info.TransmitEntities.Add(l);else info.TransmitEntities.Remove(l);
            }
            if(f.title?.IsValid==true){
                if(show)info.TransmitEntities.Add(f.title);else info.TransmitEntities.Remove(f.title);
            }
        }
    }
    void ClearViews(){
        foreach(int slot in cameras.Keys.ToArray())StopCamera(slot);
        foreach(var f in frames.Values)f.Remove();
        frames.Clear();
    }
    void UpdateViews(){
        foreach(var (slot,cam) in cameras){
            var p=Utilities.GetPlayerFromSlot(slot);
            if(!Viewer(p,Skill.Third)||p!.PlayerPawn.Raw!=cam.pawnId||!cam.prop.IsValid||!cam.body.IsValid||
               cam.body.CameraServices?.ViewEntity.Raw!=cam.handle)StopCamera(slot);
        }
        foreach(var (slot,a) in active){
            if((a.grant.mask&(int)Skill.Third)==0)continue;
            var p=Utilities.GetPlayerFromSlot(slot);
            if(Viewer(p,Skill.Third)&&p!.PlayerPawn.Value is {IsValid:true} b)Follow(p,b);
        }
        if(Server.TickCount%4!=0)return;
        if(frames.Count==0&&!active.Values.Any(x=>(x.grant.mask&(int)Skill.Health)!=0))return;
        var players=Utilities.GetPlayers();
        HashSet<(int,int)> used=new();
        foreach(var p in players){
            if(!Viewer(p,Skill.Health)||p.PlayerPawn.Value is not {IsValid:true} b||b.AbsOrigin==null)continue;
            var eye=Eye(b);
            var targets=players.Where(t=>t.IsValid&&t.TeamNum>=2&&t.TeamNum!=p.TeamNum&&t.PawnIsAlive&&
                t.PlayerPawn.Value is {IsValid:true,AbsOrigin:not null,Health:>0})
                .OrderBy(t=>V.DistanceSquared(eye,Eye(t.PlayerPawn.Value!))).Take(5);
            foreach(var t in targets){
                var key=(p.Slot,t.Slot);
                if(frames.TryGetValue(key,out var f)&&(f.viewerId!=p.PlayerPawn.Raw||f.targetId!=t.PlayerPawn.Raw||
                    f.title?.IsValid!=true||f.lines.Any(line=>!line.IsValid))){
                    frames.Remove(key);f.Remove();f=null;
                }
                if(f==null){
                    if(frames.Count>=50)continue;
                    f=SpawnFrame(p.PlayerPawn.Raw,t.PlayerPawn.Raw);
                    if(f==null)continue;
                    frames[key]=f;
                }
                used.Add(key);
                Draw(f,eye,t,t.PlayerPawn.Value!);
            }
        }
        foreach(var (key,f) in frames)if(!used.Contains(key)){frames.Remove(key);f.Remove();}
    }
}
