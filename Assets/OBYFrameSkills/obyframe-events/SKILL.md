---
name: obyframe-events
description: 使用 OBYFrame 通用事件、消息和更新事件，检查订阅、注销和暂停行为。
---

# obyframe-events

> 工程内路径 `Assets/OBYFrameSkills/obyframe-events/SKILL.md` · [模块索引](../README.md)

## 用途

提供通用事件、消息事件以及 Update、FixedUpdate、LateUpdate 事件。

## 源码位置

- `Assets/Projects/AScripts/Manager/EventManager.cs`
- `Assets/Projects/AScripts/Manager/Event/MessageEvent/GenericEvent.cs`
- `Assets/Projects/AScripts/Manager/Event/MessageEvent/MessageEvent.cs`

## 核心 API

- `EventManager.AddListener(GenericEventEnumType, string, GenericEvent_CallBack)`。
- `EventManager.RemoveListener(...)`、`RemoveAllListener(...)`、`Clear(...)`。
- `EventManager.TriggerEvent(GenericEventEnumType, string, EventParamete)`。
- `EventManager.AddUpdateListener(UpdateEventEnumType, string, UpdateEvent_CallBack, OperationModeEnumType)`。
- 对应的 `RemoveUpdateListener`、`RemoveUpdateAllListener`、`PauseAllEvent`、`RenewPauseEvent`、`Clear`。

## 调用流程

注册监听后，业务代码构造 `EventParamete` 并调用 `TriggerEvent`。对象禁用或销毁时，使用相同的事件类型、名称和回调注销。按业务需要选择 Update、FixedUpdate 或 LateUpdate，注销时保持相同的暂停模式。

## 依赖

`MTFrame.MTEvent` 中的 `EventParamete`、事件枚举和暂停模式。

## 常见错误

使用未注册的字符串事件名、忘记移除监听、在回调中假设参数类型而不做检查。

## 测试

为每个事件名注册一个监听，触发一次并断言收到参数，再移除监听并确认不会二次触发。
