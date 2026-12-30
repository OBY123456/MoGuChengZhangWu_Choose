---
name: obyframe-localization
description: 配置 OBYFrame 运行语言和翻译表，排查授权界面及动态文本的中英文显示。
---

# obyframe-localization

> 工程内路径 `Assets/OBYFrameSkills/obyframe-localization/SKILL.md` · [模块索引](../README.md)

## 用途

中文原文用作翻译键。英文从语言表查找，缺少翻译时返回原文。启动语言取决于目标项目的运行时设置。

## 源码位置

- `Assets/Authorization/Language/Scripts/LanguageManger.cs`
- `Assets/Authorization/Language/Scripts/LanguageConfig.cs`
- `Assets/Authorization/Language/Resources/Language/LanguageConfig.asset`
- `Assets/Projects/AScripts/Main/Runtime/OBYFrameRuntimeSettings.cs`
- `Assets/Editor/OBYFrameBuildWindow.cs`

## 核心 API

- `LanguageManger.Instance.GetLanguageType()` 返回 `LanguageType.中文` 或 `LanguageType.英文`。
- `LanguageManger.Instance.GetValue(string)` 在中文返回 Key，在英文从 `Resources/Language/LanguageConfig` 查值。
- `LanguageManger.Instance.GetENValue(string)` 直接取英文值。
- `LanguageConfig.GetValue(string)` 查找 `LanguageEN`。

## 语言配置流程

打包面板始终显示中文。每份模板单独保存框架语言，新建时继承当前选择，复制后可独立修改。旧模板首次迁移时，“中文版”和“英文版”按名称初始化，其余沿用运行时语言。切换模板或语言时，选中语言的产品编号有效才会同步运行时设置。编号缺失时仍保存语言选项，并禁用应用和打包。

“框架语言”写入 `Assets/Resources/OBYFrameRuntimeSettings.asset` 的 `languageType`。运行时 `LanguageManger.Awake` 优先读取该资源。资源缺失时才使用静态字段的初始值。动态创建的按钮和提示需要在创建时通过 `LanguageManger.Instance.GetValue(key)` 取文本。

授权流程在 `Awake` 时锁定当前语言，并使用对应的 `_CN` 或 `_EN` 本地 Key 和产品编号。

## 常见错误

LanguageConfig 不在 `Resources/Language`、英文 Key 缺少或重复、只修改静态字段却没有更新运行时设置资产、运行中切换语言后继续使用旧授权状态。

## 测试

分别用中文和英文重新进入授权场景，验证静态文本、动态测试按钮和授权 Key 后缀。确认打包面板保持中文，修改“框架语言”后检查 `OBYFrameRuntimeSettings.asset` 的 `languageType`。
