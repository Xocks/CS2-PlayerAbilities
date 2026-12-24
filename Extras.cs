using System;
using System.Collections.Generic;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using Player=CounterStrikeSharp.API.Core.CCSPlayerController;
using Pawn=CounterStrikeSharp.API.Core.CCSPlayerPawn;
using V=System.Numerics.Vector3;
using TimerFlags=CounterStrikeSharp.API.Modules.Timers.TimerFlags;

public sealed partial class PlayerAbilities {
    readonly Dictionary<int,(V center,float end)> smokes=new();
    readonly HashSet<(int viewer,int target)> smokePairs=new();
    readonly HashSet<(int viewer,int target)> visiblePairs=new();
    readonly Dictionary<int,int> lastRadar=new();
    readonly Dictionary<int,int> lastPulse=new();
    static readonly TraceOptions sight=new(){InteractsWith=Contents.Solid|Contents.Window|Contents.Player|Contents.Hitbox|Contents.WorldGeometry|Contents.PhysicsProp};
    void InitExtras(){
        RegisterEventHandler<EventSmokegrenadeDetonate>((ev,_)=>{
            smokes[ev.Entityid]=(new V(ev.X,ev.Y,ev.Z+52),Server.CurrentTime+20);
            return HookResult.Continue;
        });
        RegisterEventHandler<EventSmokegrenadeExpired>((ev,_)=>{
            smokes.Remove(ev.Entityid);smokePairs.Clear();return HookResult.Continue;
        });
        RegisterEventHandler<EventRoundStart>((_,_)=>{ResetExtras();return HookResult.Continue;});
        AddTimer(0.0625f,Sense,TimerFlags.REPEAT);
    }
    void ClearSlot(int slot){
        lastGround.Remove(slot);
        visiblePairs.RemoveWhere(pair=>pair.viewer==slot||pair.target==slot);
        lockedPawn.Remove(slot);
        smokePairs.RemoveWhere(pair=>pair.viewer==slot||pair.target==slot);
        lastPulse.Remove(slot);lastRadar.Remove(slot);
    }
    void ResetExtras(){
        lastRadar.Clear();smokes.Clear();smokePairs.Clear();lastPulse.Clear();lockedPawn.Clear();visiblePairs.Clear();lastGround.Clear();
    }
    static V Eye(Pawn b){
        var o=b.AbsOrigin!;
        return new(o.X,o.Y,o.Z+b.ViewOffset.Z);
    }
    static Vector Vec(V v)=>new(v.X,v.Y,v.Z);
    bool CrossSmoke(V start,V end){
        V d=end-start;
        float length=d.LengthSquared();
        if(length<1)return false;
        foreach(var smoke in smokes.Values){
            float t=Math.Clamp(V.Dot(smoke.center-start,d)/length,0,1);
            if(V.DistanceSquared(start+d*t,smoke.center)<140*140)return true;
        }
        return false;
    }
    // Keep all enemy positions local to this viewer. Never set shared spotted flags.
    void Sense(){
        foreach(var (id,smoke) in smokes)if(Server.CurrentTime>=smoke.end)smokes.Remove(id);
        smokePairs.Clear();
        visiblePairs.Clear();
        if(active.Count==0){SyncGreen();return;}
        List<Player>? players=null;
        foreach(var (slot,a) in active){
            var skills=(Skill)a.grant.mask;
            bool radar=skills.HasFlag(Skill.Radar);
            bool color=skills.HasFlag(Skill.ColorSight);
            bool smoke=smokes.Count!=0&&skills.HasFlag(Skill.SmokeSight)&&!skills.HasFlag(Skill.Outline)&&!color;
            if(!radar&&!smoke&&!color)continue;
            var p=Utilities.GetPlayerFromSlot(slot);
            if(!Viewer(p,Skill.Radar|Skill.SmokeSight|Skill.ColorSight)||p!.PlayerPawn.Value is not {IsValid:true} b||b.AbsOrigin==null)continue;
            V origin=Eye(b);
            var dots=new List<(int distance,string dir)>();
            foreach(var t in players??=Utilities.GetPlayers()){
                if(!t.IsValid||!t.PawnIsAlive||t.TeamNum<2||t.TeamNum==p.TeamNum||
                   t.PlayerPawn.Value is not {IsValid:true} target||target.AbsOrigin==null)continue;
                V point=Eye(target)-new V(0,0,4),d=point-origin;
                if(smoke||color){
                    var chest=point-new V(0,0,16);
                    bool clear=OpenRay(origin,point,b,target,smoke)||OpenRay(origin,chest,b,target,smoke);
                    if(clear)(color?visiblePairs:smokePairs).Add((slot,t.Slot));
                }
                if(!radar)continue;
                float relative=b.EyeAngles.Y-MathF.Atan2(d.Y,d.X)*180/MathF.PI;
                int sector=((int)MathF.Round(relative/45))&7;
                string dir="↑↗→↘↓↙←↖"[sector].ToString()+(d.Z>96?"+":d.Z< -96?"−":"");
                int distance=(int)MathF.Round(d.Length()*0.0254f);
                dots.Add((distance,dir+distance+"m"));
            }
            if(radar&&Server.TickCount-lastRadar.GetValueOrDefault(slot,-7)>=7){
                lastRadar[slot]=Server.TickCount;
                dots.Sort((a,b)=>a.distance.CompareTo(b.distance));
                var labels=new List<string>();
                for(int i=0;i<Math.Min(dots.Count,5);i++)labels.Add(dots[i].dir);
                p.PrintToCenterHtml("<font color='#ffcc80'>敌 "+dots.Count+"　"+string.Join("　",labels)+"</font>",1);
            }
        }
        SyncGreen();
    }
    // Queue one server-side attack edge, never issue a persistent +attack command.
    void Trigger(Player p,Pawn b){
        int tick=Server.TickCount;
        if(lastPulse.TryGetValue(p.Slot,out int last)&&tick-last<4)return;
        if((p.Buttons&PlayerButtons.Attack)!=0||(b.Flags&32)!=0||b.WaitForNoAttack||b.AbsOrigin==null||
           b.MovementServices is not {} input||b.WeaponServices is not {} weapons||
           weapons.ActiveWeapon.Value is not {IsValid:true} w||w.Clip1<=0||w.NextPrimaryAttackTick>tick)return;
        var gun=w.As<CCSWeaponBase>();
        if(gun.InReload||gun.VData is not {} data||data.WeaponType is not (CSWeaponType.WEAPONTYPE_PISTOL or
            CSWeaponType.WEAPONTYPE_SUBMACHINEGUN or CSWeaponType.WEAPONTYPE_RIFLE or CSWeaponType.WEAPONTYPE_SHOTGUN or
            CSWeaponType.WEAPONTYPE_SNIPER_RIFLE or CSWeaponType.WEAPONTYPE_MACHINEGUN))return;
        var start=Eye(b);
        float pitch=b.EyeAngles.X*MathF.PI/180,yaw=b.EyeAngles.Y*MathF.PI/180;
        var dir=new V(MathF.Cos(pitch)*MathF.Cos(yaw),MathF.Cos(pitch)*MathF.Sin(yaw),-MathF.Sin(pitch));
        var hit=Trace.TraceEndShape(Vec(start),Vec(start+dir*Math.Clamp(data.Range,1,8192)),b,sight);
        if(hit.HitEntity() is not {IsValid:true} entity||entity.DesignerName!="player")return;
        var enemy=entity.As<Pawn>();
        if(enemy.TeamNum<2||enemy.TeamNum==p.TeamNum||enemy.Health<=0||enemy.AbsOrigin==null)return;
        if(smokes.Count>0&&CrossSmoke(start,Eye(enemy))&&!Viewer(p,Skill.SmokeSight|Skill.Outline|Skill.ColorSight))return;
        const ulong attack=(ulong)PlayerButtons.Attack;
        if(((input.QueuedButtonChangeMask|input.QueuedButtonDownMask)&attack)!=0)return;
        input.QueuedButtonChangeMask|=attack;
        input.QueuedButtonDownMask|=attack;
        lastPulse[p.Slot]=tick;
    }
}
