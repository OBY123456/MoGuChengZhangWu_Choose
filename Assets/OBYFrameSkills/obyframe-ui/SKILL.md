---
name: obyframe-ui
description: 检查 OBYFrame 运行时 UGUI 交互和编辑器 Inspector 工具按钮。
---

# obyframe-ui

> 工程内路径 `Assets/OBYFrameSkills/obyframe-ui/SKILL.md` · [模块索引](../README.md)

## 用途

区分运行时 UGUI 交互和编辑器 Inspector 工具按钮。

## 组件和依赖

运行时界面使用 `UnityEngine.UI`。检查 Canvas、GraphicRaycaster 和 EventSystem 的输入模块。需要翻译的动态文本按 [中英文框架](../obyframe-localization/SKILL.md) 取值。

`Assets/Projects/AScripts/EditorSupport/ButtonAttribute.cs` 提供 `[Button]` 标记，`Assets/Editor/ButtonAttributeEditor.cs` 在 Inspector 绘制按钮。接入已有自定义 Inspector 的项目时，检查是否由对应编辑器绘制该按钮。

## 使用规则

UI 资源随游戏场景保存。需要编辑器操作按钮时使用 `[Button("显示文本")]`，实现方法保持无参数、返回 void，按钮逻辑只用于编辑器操作。

## 测试

重新编译后打开含 `[Button]` 的 ScriptableObject 或 MonoBehaviour，确认 Inspector 按钮可见并能执行。运行时 UI 使用 UGUI EventSystem 和 GraphicRaycaster。
