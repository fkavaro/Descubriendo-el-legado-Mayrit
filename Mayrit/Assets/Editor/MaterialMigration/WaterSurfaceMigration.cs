// Asigna el material de agua simple (Mayrit/Simple Water) a las mallas que usaban el WaterSurface de HDRP.
// URP no tiene sistema de agua: los WaterSurface de HDRP no dibujan nada, pero sus mallas (campo "meshRenderers")
// siguen existiendo. Este script les pone el material nuevo.
//
//   Tools > Mayrit > HDRP to URP > Water: List            (solo informe, no modifica nada)
//   Tools > Mayrit > HDRP to URP > Water: Apply Simple Water Material
//
// No usa tipos de HDRP: busca los componentes por nombre de tipo ("WaterSurface") y lee "meshRenderers"
// con SerializedObject, asi que compila aunque HDRP se desinstale (entonces los componentes aparecen como Missing).
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Mayrit.MigrationTools
{
    public static class WaterSurfaceMigration
    {
        const string WaterMaterialPath = "Assets/Materials/Water/MayritWater.mat";
        const string ReportPath = "Library/WaterMigration_Report.txt";

        [MenuItem("Tools/Mayrit/HDRP to URP/Water: List")]
        static void List() => Run(apply: false);

        [MenuItem("Tools/Mayrit/HDRP to URP/Water: Apply Simple Water Material")]
        static void Apply() => Run(apply: true);

        static void Run(bool apply)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMaterialPath);
            if (apply && (mat == null || mat.shader == null || !mat.shader.isSupported))
            {
                EditorUtility.DisplayDialog("Agua", "No se puede cargar " + WaterMaterialPath + " (o su shader da error). Revisa la consola.", "OK");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine(apply ? "=== AGUA: APLICADO ===" : "=== AGUA: LISTADO (no se ha modificado nada) ===");
            int surfaces = 0, renderers = 0, changed = 0;

            var prefabPaths = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).ToList();
            for (int i = 0; i < prefabPaths.Count; i++)
            {
                EditorUtility.DisplayProgressBar("Agua", prefabPaths[i], (float)i / prefabPaths.Count);
                var root = PrefabUtility.LoadPrefabContents(prefabPaths[i]);
                try
                {
                    bool dirty = false;
                    foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb == null || mb.GetType().Name != "WaterSurface") continue;
                        // Si el agua pertenece a un prefab anidado (p. ej. Milestones Landscape dentro de Milestone Setting),
                        // se trata en su prefab de origen y aqui se salta para no crear overrides duplicados.
                        if (PrefabUtility.IsPartOfPrefabInstance(mb.gameObject))
                        {
                            sb.AppendLine($"{prefabPaths[i]} :: {GetPath(mb.transform)}  (prefab anidado: se trata en su prefab de origen)");
                            continue;
                        }
                        surfaces++;
                        var so = new SerializedObject(mb);
                        var list = so.FindProperty("meshRenderers");
                        var geom = so.FindProperty("geometryType");
                        sb.AppendLine($"{prefabPaths[i]} :: {GetPath(mb.transform)}  (renderers: {(list != null ? list.arraySize : -1)}, geometryType: {(geom != null ? geom.intValue : -1)})");
                        if (list == null) continue;

                        // WaterSurface con geometria "Quad" (sin mallas propias): HDRP lo dibujaba como un rectangulo
                        // del tamaño de la escala del objeto en X y Z. Se sustituye por un Quad hijo con el mismo tamaño.
                        if (list.arraySize == 0 && geom != null && geom.intValue == 0)
                        {
                            sb.AppendLine("      sin mallas, geometria Quad: " + (apply ? "se crea un quad hijo 'Simple Water Quad'" : "se crearia un quad hijo 'Simple Water Quad'"));
                            if (apply && mb.transform.Find("Simple Water Quad") == null)
                            {
                                var q = new GameObject("Simple Water Quad");
                                q.layer = mb.gameObject.layer;
                                q.transform.SetParent(mb.transform, false);
                                q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                                q.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                                var qr = q.AddComponent<MeshRenderer>();
                                qr.sharedMaterial = mat;
                                qr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                                changed++;
                                dirty = true;
                            }
                        }
                        for (int k = 0; k < list.arraySize; k++)
                        {
                            var r = list.GetArrayElementAtIndex(k).objectReferenceValue as Renderer;
                            if (r == null) continue;
                            renderers++;
                            var mf = r.GetComponent<MeshFilter>();
                            sb.AppendLine($"      renderer: {GetPath(r.transform)}  mesh: {(mf && mf.sharedMesh ? mf.sharedMesh.name : "(sin mesh)")}  material: {(r.sharedMaterial ? r.sharedMaterial.name : "(ninguno)")}");
                            if (apply)
                            {
                                r.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, r.sharedMaterials.Length)).ToArray();
                                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                                changed++;
                                dirty = true;
                            }
                        }
                    }
                    if (apply && dirty) PrefabUtility.SaveAsPrefabAsset(root, prefabPaths[i]);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            EditorUtility.ClearProgressBar();

            sb.AppendLine();
            sb.AppendLine($"WaterSurface encontrados: {surfaces}   MeshRenderers de agua: {renderers}   modificados: {changed}");
            File.WriteAllText(ReportPath, sb.ToString());
            Debug.Log(sb.ToString().Split('\n').Take(8).Aggregate("", (a, l) => a + l + "\n") + "\nInforme completo: " + ReportPath);
        }

        static string GetPath(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
