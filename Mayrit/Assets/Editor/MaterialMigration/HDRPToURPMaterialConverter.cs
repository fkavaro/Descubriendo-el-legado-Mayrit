// Conversor de materiales HDRP -> URP siguiendo la guia oficial de Unity 6.7:
// https://docs.unity.com/en-us/engine/6000.7/manual/render-pipelines/universal-render-pipeline/introduction/installing-and-configuring-urp/migrating-from-hdrp/convert-hdrp-shaders-to-urp
//
// Reglas de la guia que aplica este script:
//  - HDRP/Lit            -> Universal Render Pipeline/Lit (Complex Lit si hay Coat Mask)
//  - HDRP/LitTessellation-> igual que Lit (la tesalacion no existe en URP)
//  - HDRP/Unlit          -> Universal Render Pipeline/Unlit (_UnlitColor/_UnlitColorMap -> _BaseColor/_BaseMap)
//  - _NormalMap/_NormalScale -> _BumpMap/_BumpScale
//  - Material Type Standard -> Workflow Metallic; Specular -> Workflow Specular. El resto NO tiene equivalente (se avisa).
//  - Surface Type no se mapea sola: se reconstruye (opaco / alpha clip / transparente) y se marca para revision.
//  - Mask map HDRP (R metal, G AO, B detail mask, A smoothness): se asigna a _MetallicGlossMap (R, A) y a
//    _OcclusionMap (G), que son los canales que URP lee de cada textura.
//  - Detail Map, Bent Normal Map y Height Map no tienen equivalente directo: se avisa, no se convierten.
//  - Shader Graph y shaders propios/terceros NO se tocan: aparecen en el informe.
//
// Uso (con HDRP todavia instalado, porque hace falta leer los materiales con su shader original):
//   Tools > Mayrit > HDRP to URP > Dry Run (solo informe)        <- empieza por aqui
//   Tools > Mayrit > HDRP to URP > Convert All Materials
//   Tools > Mayrit > HDRP to URP > Convert Selected (materiales o carpetas seleccionadas)
// El informe se escribe en Library/HDRPToURP_Report.txt (no se versiona).
// No hay Undo: haz commit antes de convertir y revierte con git si algo sale mal.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mayrit.MigrationTools
{
    public static class HDRPToURPMaterialConverter
    {
        const string UrpLit = "Universal Render Pipeline/Lit";
        const string UrpComplexLit = "Universal Render Pipeline/Complex Lit";
        const string UrpUnlit = "Universal Render Pipeline/Unlit";
        const string ReportPath = "Library/HDRPToURP_Report.txt";

        [MenuItem("Tools/Mayrit/HDRP to URP/Dry Run (report only)")]
        static void DryRun() => Run(AllMaterialPaths(), apply: false);

        [MenuItem("Tools/Mayrit/HDRP to URP/Convert All Materials")]
        static void ConvertAll()
        {
            if (!EditorUtility.DisplayDialog("HDRP -> URP",
                    "Se van a modificar los materiales HDRP del proyecto (sin Undo). Has hecho commit antes?",
                    "Convertir", "Cancelar")) return;
            Run(AllMaterialPaths(), apply: true);
        }

        [MenuItem("Tools/Mayrit/HDRP to URP/Convert Selected")]
        static void ConvertSelected()
        {
            var paths = new List<string>();
            foreach (var o in Selection.objects)
            {
                var p = AssetDatabase.GetAssetPath(o);
                if (string.IsNullOrEmpty(p)) continue;
                if (AssetDatabase.IsValidFolder(p))
                    paths.AddRange(AssetDatabase.FindAssets("t:Material", new[] { p }).Select(AssetDatabase.GUIDToAssetPath));
                else if (p.EndsWith(".mat")) paths.Add(p);
            }
            Run(paths.Distinct().ToList(), apply: true);
        }

        static List<string> AllMaterialPaths() =>
            AssetDatabase.FindAssets("t:Material", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).ToList();

        // ------------------------------------------------------------------ ejecucion

        static void Run(List<string> paths, bool apply)
        {
            var lit = Shader.Find(UrpLit);
            var complex = Shader.Find(UrpComplexLit);
            var unlit = Shader.Find(UrpUnlit);
            if (lit == null || complex == null || unlit == null)
            {
                EditorUtility.DisplayDialog("URP no disponible",
                    "No se encuentran los shaders de URP (Lit / Complex Lit / Unlit). Comprueba que el paquete URP esta instalado.", "OK");
                return;
            }

            var flagged = new SortedDictionary<string, List<string>>();      // aviso -> materiales
            var otherShaders = new SortedDictionary<string, List<string>>(); // shader no tratado -> materiales
            int litCount = 0, complexCount = 0, unlitCount = 0, skipped = 0;

            if (apply) AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar(apply ? "HDRP -> URP" : "HDRP -> URP (dry run)", paths[i], (float)i / paths.Count))
                        break;

                    var m = AssetDatabase.LoadAssetAtPath<Material>(paths[i]);
                    if (m == null || m.shader == null) continue;
                    string sn = m.shader.name;

                    if (sn == "HDRP/Lit" || sn == "HDRP/LitTessellation")
                    {
                        var warns = AnalyzeLit(m, sn == "HDRP/LitTessellation", out bool coat);
                        foreach (var w in warns) Add(flagged, w, paths[i]);
                        if (coat) complexCount++; else litCount++;
                        if (apply) { ConvertLit(m, coat ? complex : lit, coat); EditorUtility.SetDirty(m); }
                    }
                    else if (sn == "HDRP/Unlit")
                    {
                        Add(flagged, "UNLIT: sin emision en URP/Unlit y surface type a revisar", paths[i]);
                        unlitCount++;
                        if (apply) { ConvertUnlit(m, unlit); EditorUtility.SetDirty(m); }
                    }
                    else
                    {
                        skipped++;
                        bool urpOrBuiltin = sn.StartsWith("Universal Render Pipeline/") || sn.StartsWith("Hidden/")
                                            || sn.StartsWith("Standard") || sn.StartsWith("Legacy") || sn.StartsWith("UI/")
                                            || sn.StartsWith("Sprites/") || sn.StartsWith("TextMeshPro/") || sn.StartsWith("Unlit/");
                        if (!urpOrBuiltin) Add(otherShaders, sn, paths[i]);
                    }
                }
            }
            finally
            {
                if (apply) AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            if (apply) AssetDatabase.SaveAssets();

            var sb = new StringBuilder();
            sb.AppendLine(apply ? "=== HDRP -> URP: CONVERSION ===" : "=== HDRP -> URP: DRY RUN (no se ha modificado nada) ===");
            sb.AppendLine($"Materiales revisados: {paths.Count}");
            sb.AppendLine($"  HDRP/Lit -> URP/Lit:          {litCount}");
            sb.AppendLine($"  HDRP/Lit -> URP/Complex Lit:  {complexCount}  (tienen Coat Mask)");
            sb.AppendLine($"  HDRP/Unlit -> URP/Unlit:      {unlitCount}");
            sb.AppendLine($"  Sin tocar:                    {skipped}");
            sb.AppendLine();
            sb.AppendLine("--- REVISAR A MANO (avisos por material) ---");
            if (flagged.Count == 0) sb.AppendLine("(ninguno)");
            foreach (var kv in flagged)
            {
                sb.AppendLine($"[{kv.Value.Count}] {kv.Key}");
                foreach (var p in kv.Value) sb.AppendLine("      " + p);
            }
            sb.AppendLine();
            sb.AppendLine("--- SHADERS NO CONVERTIDOS AUTOMATICAMENTE (Shader Graph, terceros, terreno...) ---");
            if (otherShaders.Count == 0) sb.AppendLine("(ninguno)");
            foreach (var kv in otherShaders)
            {
                sb.AppendLine($"[{kv.Value.Count}] {kv.Key}");
                foreach (var p in kv.Value.Take(12)) sb.AppendLine("      " + p);
                if (kv.Value.Count > 12) sb.AppendLine($"      ... y {kv.Value.Count - 12} mas");
            }

            File.WriteAllText(ReportPath, sb.ToString());
            Debug.Log(sb.ToString().Split('\n').Take(12).Aggregate("", (a, l) => a + l + "\n") + "\nInforme completo: " + ReportPath);
            EditorUtility.RevealInFinder(ReportPath);
        }

        static void Add(SortedDictionary<string, List<string>> d, string k, string path)
        {
            if (!d.TryGetValue(k, out var l)) d[k] = l = new List<string>();
            l.Add(path);
        }

        // ------------------------------------------------------------------ analisis (avisos)

        static List<string> AnalyzeLit(Material m, bool tessellation, out bool coat)
        {
            var w = new List<string>();
            coat = Tex(m, "_CoatMaskMap") != null || F(m, "_CoatMask", 0f) > 0.001f;

            if (tessellation) w.Add("TESALACION: no existe en URP (alternativa: nodo Parallax Occlusion Mapping en Shader Graph)");

            int id = Mathf.RoundToInt(F(m, "_MaterialID", 1f));
            switch (id)
            {
                case 0: w.Add("MATERIAL TYPE: Subsurface Scattering no tiene equivalente en URP (se convierte como Standard)"); break;
                case 2: w.Add("MATERIAL TYPE: Anisotropy no tiene equivalente en URP (se convierte como Standard)"); break;
                case 3: w.Add("MATERIAL TYPE: Iridescence no tiene equivalente en URP (se convierte como Standard)"); break;
                case 5: w.Add("MATERIAL TYPE: Translucent no tiene equivalente en URP (se convierte como Standard)"); break;
            }

            if (F(m, "_SurfaceType", 0f) > 0.5f) w.Add("SURFACE TYPE: era transparente; la guia dice que se reajusta a mano (comprobar blend y orden)");
            if (Tex(m, "_DetailMap") != null) w.Add("DETAIL MAP: el Detail Map de HDRP no se mapea a URP (hay que recrear Mask/Base/Normal de detalle)");
            if (Tex(m, "_BentNormalMap") != null) w.Add("BENT NORMAL MAP: no existe en URP/Lit");
            if (Tex(m, "_HeightMap") != null) w.Add("HEIGHT MAP: no se convierte (URP usa _ParallaxMap con otra escala)");
            if (F(m, "_UseEmissiveIntensity", 0f) > 0.5f || Tex(m, "_EmissiveColorMap") != null)
                w.Add("EMISION: HDRP usa nits/exposicion; revisar intensidad en URP");
            if (Tex(m, "_MaskMap") != null && F(m, "_SmoothnessRemapMin", 0f) > 0.001f)
                w.Add("SMOOTHNESS REMAP: el minimo de remap de HDRP no existe en URP (se usa solo el maximo)");
            if (coat) w.Add("COAT MASK: convertido a Complex Lit (revisar Clear Coat)");
            return w;
        }

        // ------------------------------------------------------------------ conversion

        static void ConvertLit(Material m, Shader target, bool coat)
        {
            // 1. Leer todo ANTES de cambiar el shader.
            Color baseColor = C(m, "_BaseColor", Color.white);
            Texture baseMap = Tex(m, "_BaseColorMap");
            Vector2 tiling = baseMap ? m.GetTextureScale("_BaseColorMap") : Vector2.one;
            Vector2 offset = baseMap ? m.GetTextureOffset("_BaseColorMap") : Vector2.zero;
            Texture normalMap = Tex(m, "_NormalMap");
            float normalScale = F(m, "_NormalScale", 1f);
            Texture maskMap = Tex(m, "_MaskMap");
            float metallic = F(m, "_Metallic", 0f);
            float smoothness = F(m, "_Smoothness", 0.5f);
            float smoothMax = F(m, "_SmoothnessRemapMax", 1f);
            Color emissive = m.HasProperty("_EmissiveColorLDR") ? C(m, "_EmissiveColorLDR", Color.black) : C(m, "_EmissiveColor", Color.black);
            Texture emissiveMap = Tex(m, "_EmissiveColorMap");
            bool alphaClip = F(m, "_AlphaCutoffEnable", 0f) > 0.5f;
            float cutoff = F(m, "_AlphaCutoff", 0.5f);
            bool transparent = F(m, "_SurfaceType", 0f) > 0.5f;
            int hdrpBlend = Mathf.RoundToInt(F(m, "_BlendMode", 0f));
            bool doubleSided = F(m, "_DoubleSidedEnable", 0f) > 0.5f;
            int materialId = Mathf.RoundToInt(F(m, "_MaterialID", 1f));
            Color specColor = C(m, "_SpecularColor", Color.white);
            Texture specMap = Tex(m, "_SpecularColorMap");
            float coatMask = F(m, "_CoatMask", 0f);
            Texture coatMap = Tex(m, "_CoatMaskMap");

            // 2. Cambiar de shader.
            foreach (var k in m.enabledKeywords) m.DisableKeyword(k);
            m.shader = target;

            // 3. Albedo
            m.SetColor("_BaseColor", baseColor);
            m.SetTexture("_BaseMap", baseMap);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureOffset("_BaseMap", offset);

            // 4. Normal (_NormalMap/_NormalScale -> _BumpMap/_BumpScale)
            m.SetTexture("_BumpMap", normalMap);
            m.SetFloat("_BumpScale", normalScale);

            // 5. Workflow (Material Type)
            bool specular = materialId == 4;
            m.SetFloat("_WorkflowMode", specular ? 0f : 1f);
            if (specular)
            {
                m.SetColor("_SpecColor", specColor);
                m.SetTexture("_SpecGlossMap", specMap);
            }

            // 6. Mask map: R metal / A smoothness -> _MetallicGlossMap ; G AO -> _OcclusionMap
            m.SetTexture("_MetallicGlossMap", maskMap);
            m.SetTexture("_OcclusionMap", maskMap);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_SmoothnessTextureChannel", 0f); // alpha del metallic map
            if (maskMap != null) { m.SetFloat("_Smoothness", smoothMax); m.SetFloat("_OcclusionStrength", 1f); }
            else m.SetFloat("_Smoothness", smoothness);

            // 7. Clear coat (solo Complex Lit)
            if (coat)
            {
                m.SetFloat("_ClearCoat", 1f);
                m.SetFloat("_ClearCoatMask", coatMask > 0.001f ? coatMask : 1f);
                if (m.HasProperty("_ClearCoatMap")) m.SetTexture("_ClearCoatMap", coatMap);
            }

            // 8. Emision
            m.SetColor("_EmissionColor", emissive);
            m.SetTexture("_EmissionMap", emissiveMap);

            // 9. Superficie
            m.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
            m.SetFloat("_Cutoff", cutoff);
            m.SetFloat("_Cull", doubleSided ? (float)CullMode.Off : (float)CullMode.Back);
            m.SetFloat("_Surface", transparent ? 1f : 0f);
            // HDRP BlendMode: Alpha=0, Additive=1, PremultipliedAlpha=4  ->  URP _Blend: Alpha=0, Premultiply=1, Additive=2, Multiply=3
            m.SetFloat("_Blend", hdrpBlend == 1 ? 2f : hdrpBlend == 4 ? 1f : 0f);

            // 10. Keywords, blend y render queue con la API publica de URP (la misma que usa su inspector).
            BaseShaderGUI.SetMaterialKeywords(m, LitGUI.SetMaterialKeywords);
        }

        static void ConvertUnlit(Material m, Shader target)
        {
            Color color = C(m, "_UnlitColor", Color.white);
            Texture map = Tex(m, "_UnlitColorMap");
            Vector2 tiling = map ? m.GetTextureScale("_UnlitColorMap") : Vector2.one;
            Vector2 offset = map ? m.GetTextureOffset("_UnlitColorMap") : Vector2.zero;
            bool alphaClip = F(m, "_AlphaCutoffEnable", 0f) > 0.5f;
            float cutoff = F(m, "_AlphaCutoff", 0.5f);
            bool transparent = F(m, "_SurfaceType", 0f) > 0.5f;
            bool doubleSided = F(m, "_DoubleSidedEnable", 0f) > 0.5f;

            foreach (var k in m.enabledKeywords) m.DisableKeyword(k);
            m.shader = target;

            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", map);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureOffset("_BaseMap", offset);
            m.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
            m.SetFloat("_Cutoff", cutoff);
            m.SetFloat("_Cull", doubleSided ? (float)CullMode.Off : (float)CullMode.Back);
            m.SetFloat("_Surface", transparent ? 1f : 0f);
            BaseShaderGUI.SetMaterialKeywords(m);
        }

        // ------------------------------------------------------------------ utilidades

        static Color C(Material m, string p, Color d) => m.HasProperty(p) ? m.GetColor(p) : d;
        static float F(Material m, string p, float d) => m.HasProperty(p) ? m.GetFloat(p) : d;
        static Texture Tex(Material m, string p) => m.HasProperty(p) ? m.GetTexture(p) : null;
    }
}
