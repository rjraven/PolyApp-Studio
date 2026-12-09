// [data cleaner] PolyApp ▸ Data Cleaner: opens the app's Storage tab (enters Play mode first if needed).
using UnityEditor;
using UnityEngine;

namespace PolyApp.EditorTools
{
    public static class PolyAppDataCleanerMenu
    {
        [MenuItem("PolyApp/Data Cleaner (Storage tab)")]
        public static void Open()
        {
            PlayerPrefs.SetInt("polyapp.open.storage", 1); PlayerPrefs.Save();
            PolyApp.DataCleaner.OpenRequested = true;
            if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
        }
    }
}
