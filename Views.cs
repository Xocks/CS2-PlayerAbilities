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
        if(wall.IsAllSolid||!float.IsFinite(wall.Fraction)||wall.Fraction<1f)return false;
        // The reverse brush trace also catches a start embedded in geometry.
        var back=Trace.TraceEndShape(b,a,target,walls);
        if(back.IsAllSolid||!float.IsFinite(back.Fraction)||back.Fraction<1f)return false;
        var hit=Trace.TraceEndShape(a,b,owner,sight);
        return !hit.IsAllSolid&&hit.HitEntity()?.Index==target.Index;
    }
    static void DropGreen(Outline e,int viewer){
        if(e.greens.Remove(viewer,out var old)&&old.IsValid)old.Remove();
    }
    void SyncGreen(){
        // Destroy a viewer's old highlight even if somebody else still sees the target.
        foreach(var (target,e) in outlines){
            foreach(var (slot,g) in e.greens){
                if(!g.IsValid||!e.bound||!e.body.IsValid||!e.relay.IsValid||
                   !visiblePairs.Contains((slot,target)))DropGreen(e,slot);
            }
        }
        foreach(var (slot,target) in visiblePairs){
            if(!outlines.TryGetValue(target,out var e)||!e.bound||!e.body.IsValid||
               !e.relay.IsValid||e.greens.ContainsKey(slot))continue;
            try{
                var g=e.greens[slot]=MakeProp(e.model,e.body,true);
                g.Glow.GlowType=3;g.Glow.GlowRange=6000;
                g.Glow.GlowColorOverride=Color.Lime;g.Glow.Glowing=true;
                g.AcceptInput("FollowEntity",e.relay,g,"!activator");
            }catch{DropGreen(e,slot);}
        }
    }
    void DropVisuals(int slot){
        StopCamera(slot);
        DropOutline(slot);
        foreach(var e in outlines.Values)DropGreen(e,slot);
        foreach(var (key,f) in frames){
            if(key.viewer!=slot&&key.target!=slot)continue;
            frames.Remove(key);f.Remove();
        }
    }
    record Camera(Pawn body,uint pawnId,CDynamicProp prop,uint original,uint handle){
        public float distance=112;
        public V position;
    }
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
    static readonly Vector camMin=new(-6,-6,-6),camMax=new(6,6,6);
    void Follow(Player p,Pawn b){
        if(b.CameraServices is not {} svc||b.AbsOrigin==null)return;
        cameras.TryGetValue(p.Slot,out var cam);
        if(cam==null&&svc.ViewEntity.IsValid)return;
        if(b.Health<=0){StopCamera(p.Slot);return;}
        var eye=Eye(b);
        var angle=b.EyeAngles;
        float yaw=angle.Y*MathF.PI/180,pitch=angle.X*MathF.PI/180;
        V forward=new(MathF.Cos(pitch)*MathF.Cos(yaw),MathF.Cos(pitch)*MathF.Sin(yaw),-MathF.Sin(pitch));
        V offset=-forward*112+new V(0,0,12);
        var trace=Trace.TraceHullShape(Vec(eye),Vec(eye+offset),camMin,camMax,b,walls);
        float room=trace.IsAllSolid||!float.IsFinite(trace.Fraction)?0:
            Math.Clamp(trace.Fraction*offset.Length()-3,0,offset.Length());
        // Fall back to the player's view inside tight spaces. Separate thresholds avoid flicker.
        if(room<(cam==null?32:23)){StopCamera(p.Slot);return;}
        if(cam==null){
            var prop=Utilities.CreateEntityByName<CDynamicProp>("prop_dynamic");
            if(prop==null)return;
            try{
                prop.Spawnflags=256;
                prop.RenderMode=RenderMode_t.kRenderNone;
                prop.Collision.SolidType=SolidType_t.SOLID_NONE;
                prop.DispatchSpawn();
                if(!prop.IsValid)return;
                cam=new Camera(b,p.PlayerPawn.Raw,prop,svc.ViewEntity.Raw,prop.EntityHandle.Raw);
                cameras[p.Slot]=cam;
            }catch{if(prop.IsValid)prop.Remove();return;}
        }
        // Pull in immediately, ease back only after the obstruction clears.
        cam.distance=Math.Min(room,cam.distance+Server.TickInterval*260);
        cam.position=eye+V.Normalize(offset)*cam.distance;
        cam.prop.Teleport(Vec(cam.position),new QAngle(angle.X,angle.Y,0),null);
        if(svc.ViewEntity.Raw!=cam.handle)SetView(b,cam.handle);
    }
    sealed class Frame {
        public readonly List<CBeam> lines=new();
        public CPointWorldText? title;
        public uint viewerId,targetId;
        public string last="";
        public int tint=-1;
        public V foot,side;
        public float height,ratio;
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
                beam.Width=beam.EndWidth=i<4?0.65f:i==4?2.8f:2.1f;
                beam.Render=i<4?Color.FromArgb(210,230,240,255):i==4?Color.Black:Color.Lime;
                beam.DispatchSpawn();
            }
            var text=f.title=Utilities.CreateEntityByName<CPointWorldText>("point_worldtext")??throw new InvalidOperationException();
            text.Enabled=true;text.Fullbright=true;text.FontSize=32;text.WorldUnitsPerPx=0.19f;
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
        dir=dir.LengthSquared()<0.01f?V.UnitX:V.Normalize(dir);
        V side=new(-dir.Y,dir.X,0);
        float height=Math.Clamp(body.ViewOffset.Z+9,40,80);
        V top=new(0,0,height);
        V left=foot-side*17,right=foot+side*17;
        var l=frame.lines;
        float ratio=Math.Clamp(body.Health/(float)(body.MaxHealth>0?body.MaxHealth:100),0.01f,1f);
        bool moved=frame.foot!=foot||frame.height!=height||V.DistanceSquared(frame.side,side)>0.000025f;
        if(moved){
            Line(l[0],left,right);Line(l[1],right,right+top);Line(l[2],right+top,left+top);Line(l[3],left+top,left);
            frame.foot=foot;frame.side=side;frame.height=height;
        }
        if(moved||frame.ratio!=ratio){
            // Draw disjoint segments so the empty section never obscures remaining health.
            V bar=left-side*4+dir*1.5f;
            V fill=bar+top*ratio;
            Line(l[4],bar+top*Math.Min(ratio,0.995f),bar+top);
            Line(l[5],bar,fill);
            frame.ratio=ratio;
        }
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
        if(moved)text.Teleport(Vec(foot+top+new V(0,0,8)),new QAngle(0,MathF.Atan2(dir.Y,dir.X)*180/MathF.PI+90,90),null);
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
        if(cameras.Count==0&&active.Count==0&&frames.Count==0)return;
        foreach(var (slot,cam) in cameras){
            var p=Utilities.GetPlayerFromSlot(slot);
            if(!Viewer(p,Skill.Third)||p!.PlayerPawn.Raw!=cam.pawnId||!cam.prop.IsValid||!cam.body.IsValid||
               cam.body.CameraServices?.ViewEntity.Raw!=cam.handle)StopCamera(slot);
        }
        foreach(var (slot,a) in active){
            if((a.grant.mask&(int)Skill.Third)==0)continue;
            var p=Utilities.GetPlayerFromSlot(slot);
            if(Viewer(p,Skill.Third)&&p!.PlayerPawn.Value is {IsValid:true,Health:>0} b)Follow(p,b);
        }
        if((Server.TickCount&1)!=0)return;
        if(frames.Count==0&&!active.Values.Any(x=>(x.grant.mask&(int)Skill.Health)!=0))return;
        var players=Utilities.GetPlayers();
        HashSet<(int,int)> used=new();
        foreach(var p in players){
            if(!Viewer(p,Skill.Health)||p.PlayerPawn.Value is not {IsValid:true} b||b.AbsOrigin==null)continue;
            var eye=Eye(b);
            var viewpoint=cameras.TryGetValue(p.Slot,out var cam)?cam.position:eye;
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
                Draw(f,viewpoint,t,t.PlayerPawn.Value!);
            }
        }
        foreach(var (key,f) in frames)if(!used.Contains(key)){frames.Remove(key);f.Remove();}
    }
}
