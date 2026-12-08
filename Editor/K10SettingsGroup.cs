using UnityEditor;
using UnityEngine;

/// <summary>
/// Project Settings → 🛠️ K10: the group the K10 tools' pages sit under, given its own label so the group shows the
/// emoji too. Its page links to the pages below it. Only one package may register this path: another K10 package that
/// adds a page under K10 leaves the group to this one.
/// </summary>
static class K10SettingsGroup
{
    [SettingsProvider]
    static SettingsProvider Create() => new( "Project/K10", SettingsScope.Project )
    {
        label = "🛠️ K10",
        keywords = new[] { "k10", "k10czar" },
        guiHandler = _ => Draw(),
    };

    static void Draw()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField( "Tools by k10czar. Their settings:", EditorStyles.wordWrappedLabel );
        EditorGUILayout.Space();
        if( GUILayout.Button( "📊 Health Metrics", GUILayout.Width( 200 ) ) ) SettingsService.OpenProjectSettings( "Project/K10/Health Metrics" );
    }
}
