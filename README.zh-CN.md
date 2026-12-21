# DesktopIconFade

[![build](https://github.com/aorucshiea/DesktopIconFade/actions/workflows/build.yml/badge.svg)](https://github.com/aorucshiea/DesktopIconFade/actions/workflows/build.yml)
[![release](https://img.shields.io/github/v/release/aorucshiea/DesktopIconFade?color=3b82f6)](https://github.com/aorucshiea/DesktopIconFade/releases)
[![license](https://img.shields.io/github/license/aorucshiea/DesktopIconFade?color=3b82f6)](LICENSE)

**鼠标离开桌面，图标淡出消失；鼠标回到桌面，图标淡入恢复。**

单文件原生 Windows 小工具：无需安装、无需运行时、无后台服务、无遥测。

[English](README.md)

## 特性

| 特性 | 说明 |
|---|---|
| 淡入淡出 | 逐帧改变透明度；设置里可切为瞬间隐藏 |
| 离开后延迟 | 默认 1 秒，0–10 秒可调 |
| 停留桌面后显示 | 默认 0.7 秒，0–10 秒可调；鼠标在桌面停留够时间才开始淡入 |
| 淡入淡出时长 | 默认 1 秒，0.1–10 秒可调 |
| 任务栏为中性区 | 鼠标移到任务栏任意位置（搜索框、应用图标、天气、托盘、时钟；主/副屏）既不触发显示，也不触发隐藏，保持进入前的状态 |
| 双击锁定 | 桌面上没有任何应用窗口时，双击空白处强制隐藏图标，再双击强制显示；之后鼠标移动 / 延迟 / 自动隐藏循环都不会改变状态，直到再次双击、托盘操作或退出 |
| 壁纸变化自动同步 | 壁纸换了（如 Bing 每日图）自动重建遮盖层 |
| 高分屏 | DPI 感知，遮盖层按物理像素对齐 |
| 崩溃自愈 | 任何异常都恢复桌面并退回瞬间模式，不弹崩溃框 |
| 体积小 | 单个 exe 约 25 KB，运行内存约 30 MB |

## 界面

- 圆角无边框设置窗口，跟随系统浅色/深色主题
- 自定义开关、分段式模式切换、滑块带实时数值
- 托盘右键：设置 / 立即显示图标 / 立即隐藏图标 / 恢复默认显示 / 退出

## 使用

1. 从 [Releases](../../releases/latest) 下载 `DesktopIconFade.exe`
2. 运行，右下角出现托盘图标
3. 右键托盘 → 设置，或直接双击托盘图标
4. 设置里可勾选「开机自动启动」

系统要求：Windows 10 / 11（开发环境 Windows 11 24H2 build 26100）。无需 .NET 运行时下载，使用系统自带 .NET Framework 4.x。

## 设置项

| 项 | 默认 | 范围 |
|---|---|---|
| 启用自动隐藏 | 开 | — |
| 隐藏方式 | 淡入淡出 | 淡入淡出 / 瞬间隐藏 |
| 淡入淡出时间 | 1.0 秒 | 0.1–10 秒 |
| 离开后延迟 | 1.0 秒 | 0–10 秒 |
| 停留桌面后显示 | 0.7 秒 | 0–10 秒 |
| 开机自动启动 | 关 | — |

## 双击锁定

桌面上没有任何应用窗口时（最小化窗口、工具窗口、被隐藏的 UWP 窗口、右键菜单等弹出菜单、系统浮出面板以及 Progman / WorkerW / 任务栏等系统壳窗口不算），在**桌面空白处**双击可切换强制状态：

- 图标可见 → 强制隐藏：即使鼠标停在桌面（触发原来的自动显示逻辑）也保持隐藏
- 图标隐藏 → 强制显示：即使鼠标离开桌面、经历自动隐藏，之后再回到没有窗口的桌面也持续显示

只认桌面空白处，双击在图标格子上不会触发。锁定状态只保存在内存里（不写 `config.ini`）；重启 / 退出程序、托盘「立即显示图标 / 立即隐藏图标」或「恢复默认显示」会解除。

## 工作原理

程序**不修改桌面图标层**（`SysListView32`），而是在桌面之上、所有其他窗口之下放一个
点击穿透的窗口，画上当前壁纸，只调它的透明度：

```
透明度 0    → 图标完全可见
透明度 255  → 图标被盖住，桌面看起来就是纯壁纸
```

图标层全程保持原生渲染，所以不会黑屏、不会染色。

> 早期版本试过给图标层本身加分层：分层子窗口不会合成父窗口画好的内容，壁纸整片变黑；
> 加颜色键挖空背景对子窗口无效，满屏品红。覆盖层方案绕开了这两个坑。

壁纸路径、样式、平铺标志和文件时间戳合成签名，每秒校验；变了就重建遮盖层，不会露出旧壁纸。

## 配置文件

`%APPDATA%\DesktopIconFade\config.ini`

```ini
enabled=1
mode=fade
fade=1
delay=1
showdelay=0.7
```

异常日志：`%APPDATA%\DesktopIconFade\error.log`（上限 256 KB）

## 紧急恢复

1. 托盘右键 → **恢复默认显示**（同时暂停自动隐藏 10 秒）
2. `DesktopIconFade.exe --reset`（会先让正在运行的实例退出并还原）
3. 重启资源管理器：`taskkill /f /im explorer.exe` 然后 `start explorer`

## 已知限制

- 淡入淡出要求背景是普通图片或纯色；幻灯片 / Windows 聚焦 / 动态壁纸（如 Lively）会自动退回瞬间模式，
  切回「图片」后约 2 秒内自动恢复淡入淡出，不用重启程序。
- 遮盖层按注册表里的壁纸路径和 `WallpaperStyle` 绘制，若有细微偏差只会在淡入淡出过程中短暂可见。

## 编译

不需要 SDK，只用系统自带的 .NET Framework 4.x 编译器：

```
build.cmd
```

## 参考

- 行为参考：[AutoHideDesktopIcons](https://www.softwareok.com/?seite=Microsoft/AutoHideDesktopIcons)（SoftwareOK，闭源，未使用代码）
- 淡入淡出思路：[HideMyIcon](https://github.com/bceenaeiklmr/HideMyIcon)（MIT）

独立实现，未包含上述项目代码。

## 许可

MIT，见 [LICENSE](LICENSE)。
