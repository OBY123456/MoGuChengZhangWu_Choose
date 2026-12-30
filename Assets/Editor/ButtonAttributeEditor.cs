#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

internal abstract class ButtonAttributeEditorBase : Editor
{
    private readonly List<MethodInfo> buttonMethods = new List<MethodInfo>();
    private readonly Dictionary<MethodInfo, ButtonAttribute> buttonAttributes = new Dictionary<MethodInfo, ButtonAttribute>();

    protected virtual void OnEnable()
    {
        buttonMethods.Clear();
        buttonAttributes.Clear();
        Type type = target == null ? null : target.GetType();
        while (type != null && type != typeof(UnityEngine.Object))
        {
            MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                ButtonAttribute attribute = (ButtonAttribute)Attribute.GetCustomAttribute(method, typeof(ButtonAttribute), true);
                if (attribute == null || method.ContainsGenericParameters || method.GetParameters().Length != 0) continue;
                if (buttonAttributes.ContainsKey(method)) continue;
                buttonMethods.Add(method);
                buttonAttributes.Add(method, attribute);
            }
            type = type.BaseType;
        }
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawDefaultInspector();
        serializedObject.ApplyModifiedProperties();

        if (buttonMethods.Count == 0) return;
        EditorGUILayout.Space(6f);
        for (int i = 0; i < buttonMethods.Count; i++)
        {
            MethodInfo method = buttonMethods[i];
            ButtonAttribute attribute = buttonAttributes[method];
            string label = string.IsNullOrEmpty(attribute.Text) ? ObjectNames.NicifyVariableName(method.Name) : attribute.Text;
            if (!GUILayout.Button(label)) continue;
            try
            {
                if (!method.IsStatic) Undo.RecordObject(target, "Invoke " + method.Name);
                method.Invoke(method.IsStatic ? null : target, null);
                if (target is UnityEngine.Object) EditorUtility.SetDirty((UnityEngine.Object)target);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, target);
            }
        }
    }
}

[CustomEditor(typeof(MonoBehaviour), true)]
internal sealed class ButtonMonoBehaviourEditor : ButtonAttributeEditorBase { }

[CustomEditor(typeof(ScriptableObject), true)]
internal sealed class ButtonScriptableObjectEditor : ButtonAttributeEditorBase { }
#endif
