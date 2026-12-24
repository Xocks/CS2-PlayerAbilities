using System;
using System.Collections.Generic;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Utils;
using MenuManager;
using Player=CounterStrikeSharp.API.Core.CCSPlayerController;
using Pawn=CounterStrikeSharp.API.Core.CCSPlayerPawn;

public sealed partial class PlayerAbilities {
    readonly PluginCapability<IMenuApi?> menuCapability=new("menu:nfcore");
    IMenuApi? menus;
    public override void OnAllPluginsLoaded(bool hotReload){
        try{menus=menuCapability.Get();}catch{menus=null;}
    }
    readonly Dictionary<int,int> paused=new();
    Grant? Permission(Player p,ulong id,int uid){
        if(temporary.TryGetValue(p.Slot,out var t)&&t.id==id&&t.uid==uid)return t.grant;
        return saved.GetValueOrDefault(id);
    }
    static readonly (Skill skill,string label)[] labels={
        (Skill.Third,"第三人称"),(Skill.ColorSight,"变色透视"),(Skill.Health,"敌人框与血条"),(Skill.Edge,"边缘跳"),(Skill.Spin,"人物旋转"),
        (Skill.Aim,"普通自瞄"),(Skill.HeadLock,"持续锁头"),(Skill.Trigger,"自动扳机"),(Skill.Recoil,"后坐力抑制"),
        (Skill.Outline,"普通透视"),(Skill.Radar,"个人雷达"),(Skill.SmokeSight,"烟中轮廓"),(Skill.Flash,"防闪光"),
        (Skill.Jump,"自动连跳"),(Skill.Speed,"地面加速"),(Skill.Air,"空中加速")
    };
    void OpenSkills(Player p){
        ulong id=Id(p);
        if(id==0||p.UserId is not int uid)return;
        int slot=p.Slot;
        var grant=Permission(p,id,uid);
        if(grant==null){p.PrintToChat(" [技能] 房主暂未给你分配技能。");return;}
        if(menus==null){p.PrintToChat(" [技能] 菜单服务未加载。");return;}
        if(menus.HasOpenedMenu(p))menus.CloseMenu(p);
        var menu=menus.GetMenuForcetype("我的技能 · !hvh",MenuManager.MenuType.PanoramaMenu);
        int off=paused.GetValueOrDefault(slot)&grant.mask;
        void ChangeMine(Player q,int bit){
            if(!q.IsValid||q.Slot!=slot||q.UserId!=uid||Id(q)!=id)return;
            var current=Permission(q,id,uid);
            if(current==null||current!=grant){menus.CloseMenu(q);q.PrintToChat(" [技能] 授权已变化，请重新输入 !hvh");return;}
            int old=paused.GetValueOrDefault(slot);
            int next=bit==0?((old&current.mask)==current.mask?0:current.mask):(old^bit)&current.mask;
            paused[slot]=next;
            ClearSlot(slot);
            Refresh();
            Server.NextFrame(()=>{if(q.IsValid&&q.UserId==uid&&Id(q)==id)OpenSkills(q);});
        }
        menu.AddMenuOption(off==grant.mask?"恢复全部授权技能":"暂停全部技能",(q,_)=>ChangeMine(q,0));
        foreach(var (skill,label) in labels){
            int bit=(int)skill;
            if((grant.mask&bit)!=0)menus.AddToggle(menu,label,(off&bit)==0,(q,_)=>ChangeMine(q,bit));
        }
        menu.Open(p);
    }
    readonly Dictionary<int,(uint pawn,int tick)> lastGround=new();
    bool EdgeJump(Player p,Pawn b,bool ground,float speed,float z){
        if(ground){lastGround[p.Slot]=(p.PlayerPawn.Raw,Server.TickCount);return false;}
        if(!lastGround.Remove(p.Slot,out var prev)||prev.pawn!=p.PlayerPawn.Raw||prev.tick!=Server.TickCount-1||
            speed<40||z>0||z< -60||b.AbsOrigin is not {} o)return false;
        // Ignore stairs, ramps and normal jumps.
        var hit=Trace.TraceEndShape(new Vector(o.X,o.Y,o.Z+2),new Vector(o.X,o.Y,o.Z-20),b,sight);
        return !hit.DidHit();
    }
    readonly Dictionary<int,(Pawn pawn,uint id)> spins=new();
    static void RotateBody(Pawn b,float yaw){
        if(b.CBodyComponent?.SceneNode is not {} node)return;
        node.Rotation.Y=yaw;
        Utilities.SetStateChanged(b,"CBaseEntity","m_CBodyComponent");
    }
    void SpinBody(Player p,Pawn b){
        spins[p.Slot]=(b,p.PlayerPawn.Raw);
        RotateBody(b,MathF.IEEERemainder(Server.CurrentTime*540,360));
    }
    void RestoreStoppedSpins(){
        foreach(var (slot,last) in spins){
            var p=Utilities.GetPlayerFromSlot(slot);
            if(Viewer(p,Skill.Spin)&&p!.PlayerPawn.Raw==last.id)continue;
            spins.Remove(slot);
            if(last.pawn.IsValid&&p!=null&&p.IsValid&&p.PlayerPawn.Raw==last.id)
                RotateBody(last.pawn,last.pawn.EyeAngles.Y);
        }
    }
    void ResetMotion(){active.Clear();RestoreStoppedSpins();}
}
