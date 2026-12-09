using System.IO;
using EnhancedFishtanks.Containers;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EnhancedFishtanks.Editor
{
    /// <summary>
    /// Bakes procedurally generated container meshes into mesh assets and assigns them, so prefabs reference
    /// plain assets and never depend on generation code running in a build.
    /// </summary>
    /// <remarks>
    /// Meshes are written to a <c>Meshes</c> folder next to the prefab asset (or next to the scene for a scene
    /// object), named after the object. Re-baking overwrites the existing assets in place, so their GUIDs, and
    /// every reference to them, survive. Use the menu command on selected objects or prefab assets, or the
    /// button in the <see cref="BoxContainerMesh"/> inspector.
    /// </remarks>
    public static class ContainerMeshBaker
    {
        private const string MenuPath = "Tools/Enhanced Fishtanks/Bake Container Meshes For Selection";

        [MenuItem(MenuPath)]
        private static void BakeSelection()
        {
            int baked = 0;
            foreach (GameObject selected in Selection.gameObjects)
            {
                string prefabPath = AssetDatabase.GetAssetPath(selected);
                if (!string.IsNullOrEmpty(prefabPath))
                {
                    baked += BakePrefabAsset(prefabPath);
                }
                else
                {
                    foreach (IContainerMeshSource container in selected.GetComponentsInChildren<IContainerMeshSource>(true))
                    {
                        Bake(container, FolderForSceneObject((Component)container));
                        baked++;
                    }
                }
            }

            Debug.Log($"Baked container meshes for {baked} container(s).");
        }

        [MenuItem(MenuPath, true)]
        private static bool CanBakeSelection()
        {
            return Selection.gameObjects.Length > 0;
        }

        /// <summary>
        /// Bakes every <see cref="IContainerMeshSource"/> (box or lathe container) inside the prefab asset at <paramref name="prefabPath"/> and
        /// saves the prefab. Returns how many containers were baked.
        /// </summary>
        public static int BakePrefabAsset(string prefabPath)
        {
            string folder = Path.Combine(Path.GetDirectoryName(prefabPath) ?? "Assets", "Meshes")
                .Replace('\\', '/');
            GameObject contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                IContainerMeshSource[] containers = contents.GetComponentsInChildren<IContainerMeshSource>(true);
                foreach (IContainerMeshSource container in containers)
                {
                    Bake(container, folder, Path.GetFileNameWithoutExtension(prefabPath));
                }

                if (containers.Length > 0)
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                }

                return containers.Length;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        /// Generates the liquid and glass meshes for <paramref name="container"/>, writes them as assets into
        /// <paramref name="folder"/> and assigns them (and the pick-proxy size) on the container's references.
        /// </summary>
        /// <param name="container">The container to bake.</param>
        /// <param name="folder">Project-relative folder for the mesh assets; created if missing.</param>
        /// <param name="baseName">Asset name prefix; defaults to the container's GameObject name.</param>
        public static void Bake(IContainerMeshSource container, string folder, string baseName = null)
        {
            EnsureFolder(folder);
            baseName = string.IsNullOrEmpty(baseName) ? ((Component)container).gameObject.name : baseName;

            Mesh liquid = SaveMesh(container.CreateLiquidMesh(), $"{folder}/{baseName}_Liquid.asset");
            Mesh glass = SaveMesh(container.CreateGlassMesh(), $"{folder}/{baseName}_Glass.asset");

            foreach (MeshFilter filter in container.LiquidMeshFilters)
            {
                if (filter != null)
                {
                    Undo.RecordObject(filter, "Bake container meshes");
                    filter.sharedMesh = liquid;
                }
            }

            if (container.GlassMeshFilter != null)
            {
                Undo.RecordObject(container.GlassMeshFilter, "Bake container meshes");
                container.GlassMeshFilter.sharedMesh = glass;
            }

            if (container.PickProxy != null)
            {
                Undo.RecordObject(container.PickProxy, "Bake container meshes");
                container.PickProxy.center = container.OuterCenter;
                container.PickProxy.size = container.OuterSize;
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Writes <paramref name="generated"/> to <paramref name="path"/>. If a mesh asset already exists there its
        /// contents are replaced, keeping its GUID; otherwise a new asset is created.
        /// </summary>
        private static Mesh SaveMesh(Mesh generated, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }

            string keptName = existing.name;
            EditorUtility.CopySerialized(generated, existing);
            existing.name = keptName;
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static string FolderForSceneObject(Component component)
        {
            string scenePath = component.gameObject.scene.path;
            string sceneFolder = string.IsNullOrEmpty(scenePath) ? "Assets" : Path.GetDirectoryName(scenePath);
            return Path.Combine(sceneFolder ?? "Assets", "Meshes").Replace('\\', '/');
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent))
            {
                EnsureFolder(parent);
            }

            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }

    /// <summary>
    /// Shared inspector for container mesh generators: the default fields plus the outer size and a one-click bake
    /// button.
    /// </summary>
    public abstract class ContainerMeshEditorBase : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var container = (IContainerMeshSource)target;
            var component = (Component)target;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Outer size (m)", container.OuterSize.ToString("F3"));

            if (GUILayout.Button("Bake container meshes"))
            {
                PrefabStage stage = PrefabStageUtility.GetPrefabStage(component.gameObject);
                string assetPath = AssetDatabase.GetAssetPath(component.gameObject);
                if (!string.IsNullOrEmpty(assetPath))
                {
                    ContainerMeshBaker.BakePrefabAsset(assetPath);
                }
                else if (stage != null)
                {
                    string folder = Path.Combine(Path.GetDirectoryName(stage.assetPath) ?? "Assets", "Meshes")
                        .Replace('\\', '/');
                    ContainerMeshBaker.Bake(container, folder,
                        Path.GetFileNameWithoutExtension(stage.assetPath));
                }
                else
                {
                    string scenePath = component.gameObject.scene.path;
                    string folder = Path.Combine(
                        string.IsNullOrEmpty(scenePath) ? "Assets" : Path.GetDirectoryName(scenePath) ?? "Assets",
                        "Meshes").Replace('\\', '/');
                    ContainerMeshBaker.Bake(container, folder);
                }
            }
        }
    }

    /// <summary>Inspector for <see cref="BoxContainerMesh"/>.</summary>
    [CustomEditor(typeof(BoxContainerMesh))]
    public sealed class BoxContainerMeshEditor : ContainerMeshEditorBase
    {
    }

    /// <summary>Inspector for <see cref="LatheContainerMesh"/>.</summary>
    [CustomEditor(typeof(LatheContainerMesh))]
    public sealed class LatheContainerMeshEditor : ContainerMeshEditorBase
    {
    }
}
