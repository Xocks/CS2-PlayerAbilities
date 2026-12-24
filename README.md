# CS2 PlayerAbilities · 私人服个人技能

房主为每位玩家单独授权，玩家用 `!hvh` 开关已获授权的技能，或一键暂停、恢复。适合参与者知情同意的私人娱乐局。配套项目 [CS2 Harbor](https://github.com/Xocks/CS2-Harbor) 的 v1.0.0 安装包不含此插件。

**[下载 0.4.0 预发布版](https://github.com/Xocks/CS2-PlayerAbilities/releases/tag/v0.4.0)** · [English](#english)

## 安装与授权

1. 服务端先配置 Metamod、CounterStrikeSharp 和 MenuManagerCore（包含 shared/MenuManagerApi）。编译参考版本为 CounterStrikeSharp API 1.0.381.0。需要支持 Panorama 菜单。
2. 停服后将 ZIP 中的 `PlayerAbilities` 文件夹放进 `csgo/addons/counterstrikesharp/plugins/`。
3. 默认无人获得技能。在 DLL 旁新建 UTF-8 的 `grants.json`，将下方全零键替换为玩家的真实 SteamID64。请勿公开此文件。

```json
{
  "00000000000000000": { "mask": 65540, "speed": 150 }
}
```

4. 开服并完成 Steam 身份验证后，示例玩家会开启第三人称和连跳（65536 + 4）。输入 `!hvhcam` 切换视角。暂停状态在离服或换图时重置。停服后删除对应条目即可撤权，空名单写 `{}`，下次加载生效。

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

只部署 `bin/Release/net10.0/PlayerAbilities.dll`。预发布 DLL 用 Roslyn 直接编译，SDK 项目文件尚未实际构建。

## English

Server-side CounterStrikeSharp plugin for private matches with consenting players. Install MenuManagerCore and its shared API first. With the server stopped, extract the plugin folder into `csgo/addons/counterstrikesharp/plugins/`. Save the JSON example as `grants.json` beside the DLL, replacing the zeros with a verified SteamID64. The example grants third person and auto-hop. Start the server and use `!hvh` for the Chinese menu or `!hvhcam` to toggle the camera. No abilities are granted by default. This preview has been compiled but has not been playtested.
