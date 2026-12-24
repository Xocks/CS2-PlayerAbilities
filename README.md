# CS2 PlayerAbilities · 私人服个人技能

**[服务端插件 ZIP](https://github.com/Xocks/CS2-PlayerAbilities/releases/download/v0.5.1/PlayerAbilities-0.5.1.zip) · [独立管理面板 EXE](https://github.com/Xocks/CS2-PlayerAbilities/releases/download/v0.5.1/PlayerAbilitiesManager.exe) · [English](#english)**

房主在 Windows x64 上选择在线玩家，勾选技能并应用。玩家用 `!hvh` 暂停、恢复已授权的技能，用 `!hvhcam` 切换第三人称。仅用于参与者知情同意的私人娱乐局。

## 0.5.1 显示修订

- 变色轮廓按观察者单独创建和移除绿色实体。以角色眼位为准，向目标头部和胸部做双向墙体检查。烟雾或墙体阻挡时使用红色。
- 第三人称贴墙立即缩进，空间不足时暂回第一人称，离开后恢复。死亡、重生和断线会清理旧镜头。
- 方框与血条按当前镜头朝向绘制，每两帧检查一次位置，分开绘制剩余和损失血量。仍为世界实体，可能被场景遮挡。

已编译，未进服验证。已有 0.5.0 面板可继续使用，仅需停服替换 DLL。面板自身版本仍为 0.5.0。

## 安装 0.5.1

1. 服务端需 Metamod、CounterStrikeSharp 和 MenuManagerCore（含 shared/MenuManagerApi 和 Panorama 菜单）。编译参考版本为 CounterStrikeSharp API 1.0.381.0。
2. 停服后将 ZIP 中的 `PlayerAbilities` 文件夹解压至 `csgo/addons/counterstrikesharp/plugins/`。从 0.4.0 升级时备份并保留原有 `grants.json`，仅替换 DLL。重新开服。
3. 选择一种入口。独立使用时，在服务端电脑运行 `PlayerAbilitiesManager.exe`，点「选择插件」定位已安装的 `PlayerAbilities.dll`。[CS2 Harbor 1.1.0](https://github.com/Xocks/CS2-Harbor) 已内置面板，从「玩家管理 → 打开技能面板」进入，自动定位饰品服目录。两种入口共用本机预设。
4. 等待真人玩家完成 Steam 验证。选中玩家，勾选技能，按需设置速度或记住授权，点击「应用到玩家」并核对回执。修改无需重启。清空后应用可撤销全部授权。

面板需要 Windows x64、.NET Framework 4.8 和插件目录读写权限。程序未签名。面板使用本机文件通信，不监听网络端口。请限制插件目录写权限，仅允许可信管理者写入。0.4.0 不支持面板。

## 预设和授权

- 在预设框输入名称并保存。预设只保存技能和速度，载入后仍要点击应用。本机设置位于 `%LOCALAPPDATA%\CS2PlayerAbilities`。
- 默认无人获权。临时授权在换图或离服后清除。勾选记忆可长期保留。取消记忆并应用会移除之前的长期授权。重新应用将重置玩家暂停状态。
- 面板在前台空闲时每 5 秒刷新。编辑中暂停自动刷新。未收到回执时先刷新核对，检查加载的插件版本和目录权限。

## 可选手动配置

停服后可在 DLL 旁编辑 UTF-8 的 `grants.json`。用真实 SteamID64 替换全零键，下例授予第三人称与连跳。请勿公开授权文件。

```json
{
  "00000000000000000": { "mask": 65540, "speed": 150 }
}
```

## 技能值

将所需技能的值各加一次得到 `mask`。每条授权都需填写 `speed`，允许 110 到 200。请勿使用已撤销的 128。

| 技能 | 值 | 技能 | 值 |
| --- | ---: | --- | ---: |
| 普通自瞄 | 1 | 防闪光 | 2 |
| 按住跳跃连跳 | 4 | 地面加速 | 8 |
| 空中加速 | 16 | 后坐力抑制 | 32 |
| 敌人轮廓 | 64 | 自动扳机（实验） | 256 |
| 方向和距离 | 512 | 烟中轮廓 | 1024 |
| 持续锁头 | 2048 | 变色轮廓 | 4096 |
| 敌人框与血条 | 8192 | 边缘跳 | 16384 |
| 人物旋转（实验） | 32768 | 第三人称 | 65536 |

持续锁头优先于普通自瞄，自动扳机需单独授权。血条使用世界坐标，仅显示最近五名敌人。烟雾会保留。第三人称碰墙、死亡后视角恢复和隔墙变色仍待实测。

## 本地编译

安装 .NET 10 SDK，将路径改为服务端的 CounterStrikeSharp 目录。

```powershell
dotnet build -c Release "-p:CssRoot=C:\CS2\game\csgo\addons\counterstrikesharp"
```

部署 `bin/Release/net10.0/PlayerAbilities.dll`。使用 Windows 的 .NET Framework 编译器运行 `Panel\build.cmd` 构建独立面板。发布 DLL 已用 Roslyn 直接编译，SDK 项目文件未实际构建。

## English

Version 0.5.1 updates per-viewer visibility colors, camera collision and health bars. Keep the 0.5.0 manager and replace only the server DLL when upgrading. On a private server with consenting players, install CounterStrikeSharp and MenuManagerCore with MenuManagerApi. Stop the server and extract the [plugin ZIP](https://github.com/Xocks/CS2-PlayerAbilities/releases/download/v0.5.1/PlayerAbilities-0.5.1.zip) into `csgo/addons/counterstrikesharp/plugins/`. Keep grants.json when upgrading. Start the server.

Run the [standalone manager](https://github.com/Xocks/CS2-PlayerAbilities/releases/download/v0.5.1/PlayerAbilitiesManager.exe) on the server PC (Windows x64, .NET Framework 4.8) and select the installed DLL. Alternatively, use Players → Open ability manager in Harbor 1.1.0. Both use local files. Restrict write access to trusted admins. Select a verified player, check abilities and apply. Saving a preset stores only the selection and speed. Clearing and applying revokes access. Unchecking Remember and applying removes saved access. Use `!hvh` in game. Unsigned preview, compiled but not playtested.
