using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Project Settings → 🛠️ K10: the group the K10 tools' pages sit under, given its own label so the group shows the
/// emoji too. Its page links to every K10 page under it. Each K10 package carries a copy of this class, so the group
/// is labeled with any of them installed; the first assembly by name registers it and the others step back.
/// </summary>
static class K10SettingsGroup
{
    const string PATH = "Project/K10";

    [SettingsProvider]
    static SettingsProvider Create()
    {
        var owner = TypeCache.GetMethodsWithAttribute<SettingsProviderAttribute>()
            .Where( m => m.DeclaringType != null && m.DeclaringType.Name == nameof( K10SettingsGroup ) )
            .Select( m => m.DeclaringType.Assembly.GetName().Name )
            .OrderBy( n => n, StringComparer.Ordinal )
            .FirstOrDefault();
        if( owner != typeof( K10SettingsGroup ).Assembly.GetName().Name ) return null;
        return new SettingsProvider( PATH, SettingsScope.Project )
        {
            label = "🛠️ K10",
            keywords = new[] { "k10", "k10czar" },
            guiHandler = _ => Draw(),
        };
    }

    static (string path, string label)[] pages;

    // the pages of the K10 assemblies under the group, found once per domain
    static (string path, string label)[] Pages() => TypeCache.GetMethodsWithAttribute<SettingsProviderAttribute>()
        .Where( m => m.ReturnType == typeof( SettingsProvider ) && m.GetParameters().Length == 0
            && m.DeclaringType != null && m.DeclaringType.Name != nameof( K10SettingsGroup )
            && m.DeclaringType.Assembly.GetName().Name.StartsWith( "K10." ) )
        .Select( m => { try { return m.Invoke( null, null ) as SettingsProvider; } catch { return null; } } )
        .Where( p => p != null && p.settingsPath.StartsWith( PATH + "/" ) )
        .Select( p => ( p.settingsPath, p.label ) )
        .OrderBy( p => p.label, StringComparer.Ordinal )
        .ToArray();

    static void Draw()
    {
        pages ??= Pages();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField( "Tools by k10czar. Their settings:", EditorStyles.wordWrappedLabel );
        EditorGUILayout.Space();
        foreach( var page in pages )
            if( GUILayout.Button( page.label, GUILayout.Width( 200 ) ) ) SettingsService.OpenProjectSettings( page.path );
    }
}
