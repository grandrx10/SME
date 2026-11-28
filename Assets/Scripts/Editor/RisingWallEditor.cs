using UnityEditor;
using UnityEngine;

namespace SuddenMageEncounter.EditorTools
{
    /// <summary>
    /// Rising Wall: drag where it starts (green arrow) and stops (red arrow) up and down in the Scene view (the squares
    /// are drawn whenever gizmos are on). Dragging either turns Custom Heights on; off, it goes from the map's bottom to its top.
    /// </summary>
    [CustomEditor(typeof(RisingWall))]
    public class RisingWallEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.HelpBox("Scene view: green = where it starts, red = where it stops. Drag the arrows (that turns Custom Heights on). Heights are from this object.", MessageType.None);
        }

        void OnSceneGUI()
        {
            var w = (RisingWall)target;
            Vector3 c = w.MapBounds(out var b) ? b.center : w.transform.position;
            w.Heights(out float from, out float to);
            float size = HandleUtility.GetHandleSize(new Vector3(c.x, from, c.z));

            EditorGUI.BeginChangeCheck();
            Handles.color = new Color(0.3f, 1f, 0.4f);
            Vector3 s = Handles.Slider(new Vector3(c.x, from, c.z), Vector3.up, size * 1.2f, Handles.ArrowHandleCap, 0.25f);
            Handles.color = new Color(1f, 0.3f, 0.2f);
            Vector3 e = Handles.Slider(new Vector3(c.x + size * 0.6f, to, c.z), Vector3.up, size * 1.2f, Handles.ArrowHandleCap, 0.25f);
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(w, "Move Rising Wall");
            float y0 = w.transform.position.y;
            w.customHeights = true;
            w.startHeight = s.y - y0;
            w.stopHeight = Mathf.Max(e.y - y0, w.startHeight);
            EditorUtility.SetDirty(w);
        }
    }
}
