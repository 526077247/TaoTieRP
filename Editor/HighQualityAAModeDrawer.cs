using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines.Editor
{
    [CustomPropertyDrawer(typeof(SMAABuildAttribute))]
    public sealed class SMAABuildDrawer : PropertyDrawer
    {
        static readonly GUIContent include = new("SMAA 打包",
            "勾选后可在运行时切换到 SMAA。已选择 SMAA 时自动包含。WebGL 1 始终剔除。");

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var path = property.propertyPath;
            var aa = property.serializedObject.FindProperty(
                path.Substring(0, path.LastIndexOf('.') + 1) + nameof(CameraBufferSettings.postProcessAA));
            bool required = aa != null && !aa.hasMultipleDifferentValues &&
                aa.intValue == (int)CameraBufferSettings.PostProcessAA.SMAA;
            using var scope = new EditorGUI.PropertyScope(position, include, property);
            using var disabled = new EditorGUI.DisabledScope(required);
            EditorGUI.BeginChangeCheck();
            bool keep = EditorGUI.Toggle(position, scope.content, required || !property.boolValue);
            if (EditorGUI.EndChangeCheck()) property.boolValue = !keep;
        }
    }

    [CustomPropertyDrawer(typeof(MSAAFieldAttribute))]
    public class HighQualityAAModeDrawer : PropertyDrawer
    {
        const int DeferredModeIndex = 1;

        bool IsDeferred(SerializedProperty property)
        {
            string path = property.propertyPath;
            int firstDot = path.IndexOf('.');
            if (firstDot >= 0)
            {
                string root = path.Substring(0, firstDot);
                SerializedProperty mode = property.serializedObject.FindProperty(root + ".renderingMode");
                if (mode != null)
                    return mode.enumValueIndex == DeferredModeIndex;
            }

            if (GraphicsSettings.currentRenderPipeline is TaoTieRenderPipelineAsset rpAsset)
                return rpAsset.settings.renderingMode ==
                    TaoTieRenderPipelineSettings.RenderingMode.Deferred;

            return false;
        }

        bool IsHighQualityAAMode(SerializedProperty property)
        {
            return property.type == "Enum" &&
                property.enumNames.Length == 5 &&
                property.enumDisplayNames[0] == "Off" &&
                property.enumDisplayNames[1] == "TAA";
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            // Hide non-HighQualityAAMode enum fields (e.g. msaaSamples) in deferred
            if (property.propertyType == SerializedPropertyType.Enum &&
                !IsHighQualityAAMode(property) &&
                IsDeferred(property))
            {
                return 0f;
            }
            return EditorGUI.GetPropertyHeight(property, label, true);
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            // Skip non-HighQualityAAMode enum fields (e.g. msaaSamples) in deferred
            if (property.propertyType == SerializedPropertyType.Enum &&
                !IsHighQualityAAMode(property) &&
                IsDeferred(property))
            {
                return;
            }

            if (property.propertyType == SerializedPropertyType.Enum &&
                IsHighQualityAAMode(property))
            {
                bool deferred = IsDeferred(property);
                string[] names = property.enumDisplayNames;
                int current = property.enumValueIndex;

                EditorGUI.BeginProperty(position, label, property);

                Rect popupRect = EditorGUI.PrefixLabel(position, label);
                GUIContent displayLabel = new GUIContent(names[current]);
                if (deferred && current > 1)
                    displayLabel.text = "Off";

                if (EditorGUI.DropdownButton(popupRect, displayLabel, FocusType.Keyboard, EditorStyles.popup))
                {
                    var menu = new GenericMenu();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (deferred && i > 1)
                        {
                            menu.AddDisabledItem(new GUIContent(names[i]));
                        }
                        else
                        {
                            int idx = i;
                            menu.AddItem(new GUIContent(names[i]), i == current, () =>
                            {
                                property.serializedObject.Update();
                                property.enumValueIndex = idx;
                                property.serializedObject.ApplyModifiedProperties();
                            });
                        }
                    }
                    menu.DropDown(popupRect);
                }

                EditorGUI.EndProperty();
            }
            else
            {
                EditorGUI.PropertyField(position, property, label, true);
            }
        }
    }
}
