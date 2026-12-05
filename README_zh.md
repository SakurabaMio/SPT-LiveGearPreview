# Live Gear Preview

[English](README.md) | **简体中文**

面向 **SPT 4.1.6**的客户端插件：将 **OVERALL** 页面的实时 3D 角色模型直接显示在背包 **GEAR（装备）** 页面左侧装备栏后方，替代原版纯色剪影。

## 主要特性

- **全场景支持**：支持主菜单 / 仓库 / 藏身处 GEAR 页面、战局内背包 GEAR 页面，以及 Scav 撤离后的战利品转移界面；战局内搜刮敌人尸体时不会误显示在敌方装备栏中。
- **自动隐藏原版剪影**：显示 3D 模型时自动隐藏装备栏后方的 `character_pmc` 剪影图像，不拦截全局 `OnPopulateMesh`，无逐帧 UI 扫描。
- **左键拖拽旋转**：在装备槽位之间的空白区域按住鼠标左键拖拽即可旋转 3D 角色，支持记住朝向角度与灵敏度调节。
- **实时外观与动作同步**：
  - 头盔、护甲、胸挂、背包、面罩、眼镜、耳机、袖标及挂载武器均由 `PlayerBody.SlotView` 事件驱动实时刷新。
  - 手持武器装备、切换、卸下或改装配件时，通过 `ObjectsFactory.CreateItemAsync` 异步预加载资产并立即重建持枪姿态与武器模型。
- **高性能与低内存开销**：
  - 无逐帧场景/UI 遍历。
  - 在背包界面内切换 `GEAR / HEALTH / OVERALL / TASKS` 时仅挂起 `SetActive(false)`，切回瞬时复用。
  - 关闭背包界面时立即调用 `PlayerModelView.Close()` 释放资产包、`RenderTexture` 与武器对象池实例，不影响战局帧率。
- **F12 双语菜单**：默认英文界面，可在 F12 配置页一键切换为简体中文。

## 安装方法

1. 关闭游戏。
2. 从 [Releases](https://github.com/SakurabaMio/SPT-LiveGearPreview/releases) 下载 `LiveGearPreview-1.0.0.zip` 并解压到 SPT 游戏根目录（确保文件路径为 `BepInEx\plugins\LiveGearPreview.dll`）。
3. 启动游戏后按 `F12` 打开 **Live Gear Preview**，支持随时切换语言、开关与位置缩放微调。

## 从源码构建

在 Windows PowerShell 中运行：

```powershell
.\build.ps1
```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
