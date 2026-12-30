using System;

/// <summary>轻量 Inspector 按钮特性，兼容原有 [Button("...")] 写法。</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true, AllowMultiple = false)]
public sealed class ButtonAttribute : Attribute
{
    public string Text { get; private set; }

    public ButtonAttribute()
    {
        Text = string.Empty;
    }

    public ButtonAttribute(string text)
    {
        Text = text ?? string.Empty;
    }
}
