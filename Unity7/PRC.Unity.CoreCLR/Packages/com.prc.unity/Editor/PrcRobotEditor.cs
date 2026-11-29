using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PRC.Unity.Editor
{
    /// <summary>
    /// Inspector of PrcRobot: its fields, and while playing the robot's state, its driver
    /// settings and buttons to set it up again or disconnect. The preset and driver classes
    /// are the server's: PRC > Check Server Connection lists how many it has.
    /// </summary>
    [CustomEditor(typeof(PrcRobot))]
    public class PrcRobotEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var robot = (PrcRobot)target;
            if (!Application.isPlaying) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Status", robot.Status.ToString());
            if (!string.IsNullOrEmpty(robot.StatusMessage))
                EditorGUILayout.HelpBox(robot.StatusMessage, robot.Status == PrcRobotStatus.Failed ? MessageType.Warning : MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Set up again")) _ = robot.SetupAsync();
                if (GUILayout.Button("Disconnect")) robot.Disconnect();
            }
            if (robot.IsReady && robot.Settings.Count > 0)
            {
                EditorGUILayout.LabelField("Driver settings", EditorStyles.boldLabel);
                foreach (KeyValuePair<string, string> setting in robot.Settings)
                    EditorGUILayout.LabelField(setting.Key, setting.Value);
            }
            Repaint();
        }
    }
}
