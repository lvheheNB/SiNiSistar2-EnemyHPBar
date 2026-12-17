# SiNiSistar 2 — 怪物血条 / EnemyHPBar

给《SiNiSistar 2》的怪物头顶加一条哥特风血条：按怪物真实血量比例实时显示，数字随伤害同步变化，带掉血残影和受击闪白。

另外附带两个可选 QoL 功能（默认开启，可在游戏设置里单独关掉）：

- **取消后摇**：普通攻击收招阶段按移动/跳跃可以立刻取消收招
- **左侧立绘缩小**：左侧的人物立绘缩小到 0.42 倍并贴到左下角

![预览](preview.png)

## 运行环境

- 游戏：SiNiSistar 2 **v1.3.1-2b770f7**（Unity 2022.3.62f2，IL2CPP）
- 依赖：**BepInEx 6.0.0-be.793**（IL2CPP 版）

> 仅在 v1.3.1 上实测；其他版本未验证，不兼容时请反馈。

## 安装

1. 确认游戏目录 `BepInEx\` 已经装好 BepInEx 6（IL2CPP 版），`BepInEx\plugins\` 存在。
2. 把压缩包里的 `BepInEx\` 文件夹直接合并进游戏根目录，最终结构为：

```
<游戏目录>\BepInEx\plugins\EnemyHPBar.dll
<游戏目录>\BepInEx\plugins\EnemyHPBar\bar256.raw
<游戏目录>\BepInEx\plugins\EnemyHPBar\bar256.json
```

3. 启动游戏即可。首次运行会在 `BepInEx\config\dafish.sin2.enemyhp.cfg` 生成配置文件。

## 卸载

删除 `BepInEx\plugins\EnemyHPBar.dll` 和 `BepInEx\plugins\EnemyHPBar\` 文件夹即可。

## 游戏内开关

`设置 → 游戏设定` 里会多出三行：

| 开关 | 默认 | 说明 |
|---|---|---|
| 怪物血条 | 开 | 血条总开关 |
| 取消后摇 | 开 | 攻击后摇时按移动/跳跃立即取消 |
| 左侧立绘缩小 | 开 | 左侧立绘缩到 0.42 倍；关掉恢复原大小 |

## 配置

`BepInEx\config\dafish.sin2.enemyhp.cfg`，改完重启游戏生效：

| 键 | 默认 | 说明 |
|---|---|---|
| ShowBars | true | 血条总开关 |
| BarScale | 1.25 | 血条整体大小（0.3 ~ 4） |
| HeightOffset | 1.15 | 取不到精灵轮廓时的兜底高度偏移 |
| HideFull | false | 满血时隐藏 |
| ShowNumber | true | 显示 `当前/最大` 数字 |
| DistanceScale | true | 远近距离缩放 |
| ScaleNear / ScaleFar / MinScale | 6 / 26 / 0.55 | 6 米开始缩，26 米缩到 0.55 倍 |
| MaxDist | 45 | 超过 45 米不画 |
| Offscreen | Off | Off / Edge（屏幕外边缘提示） |
| AnchorPixelOffset | 0 | 血条额外上抬像素 |
| DebugLog | false | 每 2 秒打印一条诊断（排查用） |
| CancelRecovery | true | 取消后摇开关（Combat 段） |
| PortraitScale | 0.42 | 左侧立绘缩放（Display 段） |
| PortraitX / PortraitY | 0.105 / 0.01 | 立绘左下角在父容器宽/高上的比例位置 |
| ShowPortrait | true | 左侧立绘缩小开关（Display 段） |

## 说明 / 已知限制

- 仅供单机使用；不修改敌人数据，只是读血量画界面。
- 只对游戏内 `EnemyObject` 生效；存档点/据点这类没有敌人的场景不会画血条。
- 血条高度主要按精灵网格真实轮廓计算，`HeightOffset` 只是兜底。
- 取消后摇只放开移动和跳跃，不改变伤害和判定。
- 左侧立绘大小/位置与游戏原本的布局不同，介意的话把「左侧立绘缩小」关掉即可。

## 从源码构建

需要 Roslyn `csc`（.NET Framework 4.7.2 的 csc 即可）和游戏目录 `BepInEx\interop\` 下生成的程序集。参考：

```powershell
csc.exe /nologo /target:library /langversion:10 /platform:x64 /optimize+ /codepage:65001 `
  /out:EnemyHPBar.dll /r:<各 interop 与 BepInEx 程序集> src\EnemyHPBar.cs
```

## 许可

代码以 MIT 许可证发布，见 [LICENSE](LICENSE)。血条美术素材为作者提供。
本项目与游戏原作者无关。
