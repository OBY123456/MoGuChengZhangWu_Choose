---
name: obyframe-core
description: 接入 OBYFrame 的基础行为、单例和协程，核对跨场景生命周期和文件读取。
---

# obyframe-core

> 工程内路径 `Assets/OBYFrameSkills/obyframe-core/SKILL.md` · [模块索引](../README.md)

## 用途

描述 OBYFrame 的基础行为、单例对象和跨场景生命周期。

## 源码位置

- `Assets/Projects/AScripts/Main/Behaviour/MainBehavior.cs`
- `Assets/Projects/AScripts/Main/Behaviour/MonoSingle.cs`
- `Assets/Projects/AScripts/Main/System/MainSystem.cs`
- `Assets/Projects/AScripts/Manager/Sources/Interface/ISources.cs`

## 核心 API

- `MainBehavior.Target` 返回当前 GameObject。
- `MonoSingle<T>.Instance` 会查找或创建实例。仅检查实例时使用 `ExistingInstance`，避免清理阶段意外创建对象。
- `MainSystem.Instance` 懒创建并保持跨场景对象。
- `MainSystem.OnStartCoroutine(IEnumerator)` 启动协程。
- `MainSystem.OnStopCoroutine(IEnumerator)` 停止协程。
- `MainSystem.Instance.ReadWebData(path, callback)` 在编辑器或 Windows 构建中添加 `file://`，在 Android 播放器中使用原始路径。其他平台接入前检查编译分支和路径格式。

## 使用规则

继承 `MainBehavior` 时使用其受保护生命周期，不重复创建全局系统。只有确实需要跨场景存在的对象才调用 `DontDestroyOnLoad`。不要在 Core 中加入项目玩法状态。

## 依赖

UnityEngine、UnityWebRequest、`ISources`。`MainSystem` 还依赖 `MTFrame` 命名空间。

## 常见错误

- 多次手动创建 MainSystem。
- 把场景专属资源挂到跨场景对象导致资源无法释放。
- 在 Android 继续拼接 `file://`。

## 测试

确认工程编译成功。调用后和切换场景后分别检查 MainSystem 的实例数量，在目标平台验证文件读取路径和失败处理。
