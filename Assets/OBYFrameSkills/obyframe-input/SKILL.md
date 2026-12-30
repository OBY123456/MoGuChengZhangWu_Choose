---
name: obyframe-input
description: 接入鼠标和 TUIO，排查 Touch 层、UGUI 与三维对象的点击命中。
---

# obyframe-input

> 工程内路径 `Assets/OBYFrameSkills/obyframe-input/SKILL.md` · [模块索引](../README.md)

## 用途

处理鼠标、TUIO 和 Touch 层对象的统一点击入口。

## 源码位置

- `Assets/Module/TouchDemo/Scripts/ClickManager.cs`
- `Assets/Module/TouchDemo/Scripts/BaseTouch.cs`
- `Assets/Projects/AScripts/ZS/RTuio.cs`

## 核心 API

- `RTuio.TuioPort` 读写 TUIO 端口，写入后重连。
- `RTuio.Open()`、`RTuio.Hide()` 控制 TUIO 服务。
- `ClickEvent.OnClickEvent(Vector3)` 发布屏幕坐标。
- `BaseTouch.OnTouch(Vector3)` 是交互对象的扩展点。
- `ClickManager` 支持 UGUI、3D 和 UGUI/3D 组合检测，使用 `Touch` Layer 做过滤。

## 接入要求

- 导入脚本优先复用名为 `Touch` 的层。缺失时尝试使用可用槽位，编号因工程而异。通过 `LayerMask.NameToLayer("Touch")` 获取编号，若返回负数，先检查 Tags and Layers 中是否有空位。
- `BaseTouch.Awake` 会设置对象所在层。派生类重写时调用基类方法。3D 射线需要能命中对应层上的 Collider，UGUI 需要有效的 EventSystem 和 GraphicRaycaster。
- 核对各场景 EventSystem 使用的输入模块。项目同时依赖旧输入接口和新输入模块时，检查输入处理设置能否兼容两者。仅对目标工程实际使用的输入设备和模块做结论。

## 常见错误

Touch 层不存在、主相机没有 MainCamera Tag、UGUI 没有 EventSystem/GraphicRaycaster、TUIO 端口被占用。

## 测试

先用鼠标点击，再用 TUIO cursor，确认 `ClickManager` 的射线命中和 `BaseTouch.OnTouch` 均能执行。
