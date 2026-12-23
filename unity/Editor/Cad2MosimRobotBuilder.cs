// SPDX-License-Identifier: GPL-3.0-or-later
// cad2mosim: build a MoSim Builder robot prefab from cad2mosim's .dae parts and placement.json.
//
// This file lives in the cad2mosim repo (unity/Editor/) and is copied into a MoSimBuilder working copy at
// Assets/cad2mosim/Editor/ by tools/install_into_mosim.py. It uses MoSimBuilder's own builders (BuildFrame,
// Buildelevator, Generators.BuildAssembly), read at MoSimBuilder commit 2c1a4130 (branch Stable).
//
// Headless:
//   unity run <MoSimBuilder> -- -executeMethod Cad2Mosim.Cad2MosimRobotBuilder.BuildFromCommandLine \
//       -cad2mosimInput <folder with placement.json and .dae files> -cad2mosimRobot <RobotName> \
//       [-cad2mosimSeason Rebuilt] [-cad2mosimReport <report.txt>]
// In the Editor: menu cad2mosim > Build Robot From Folder...

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Generators;
using UnityEditor;
using UnityEngine;
using Util;

namespace Cad2Mosim
{
    public static class Cad2MosimRobotBuilder
    {
        const string AssemblyFolder = "Assets/Resources/Parts/Assembly";
        const string RobotsFolder = "Assets/Resources/Robots";

        // ---- placement.json (written by tools/mosim_spike.py) ----

        [Serializable]
        class Placement
        {
            public PlacementPart @base;
            public PlacementComponent[] components;
        }

        [Serializable]
        class PlacementPart
        {
            public string file;
            public int triangles;
        }

        [Serializable]
        class PlacementComponent
        {
            public string file;
            public int triangles;
            public string joint;
            public string type;
            public float[] position_unity_m;
            public float[] travel_direction_unity;
            public float travel_m;
            public string parent_component;
        }

        class StudentError : Exception
        {
            public StudentError(string message) : base(message) { }
        }

        // ---- entry points ----

        [MenuItem("cad2mosim/Build Robot From Folder...")]
        static void BuildFromMenu()
        {
            var folder = EditorUtility.OpenFolderPanel("Pick the folder with placement.json and the .dae files", "", "");
            if (string.IsNullOrEmpty(folder)) return;
            var robot = SafeName(Path.GetFileName(folder.TrimEnd('/', '\\')));
            try
            {
                var report = Build(folder, robot, "Rebuilt", showMosimDrivetrain: false);
                Debug.Log(report);
                EditorUtility.DisplayDialog("cad2mosim", $"Built robot \"{robot}\". The report is in the Console.", "OK");
            }
            catch (StudentError e)
            {
                EditorUtility.DisplayDialog("cad2mosim", e.Message, "OK");
            }
        }

        /// <summary>Entry point for `unity run ... -- -executeMethod Cad2Mosim.Cad2MosimRobotBuilder.BuildFromCommandLine`.</summary>
        public static void BuildFromCommandLine()
        {
            try
            {
                var input = Arg("-cad2mosimInput") ?? throw new StudentError(
                    "Tell me where the robot's files are: add -cad2mosimInput <folder> (the folder with placement.json).");
                var robot = Arg("-cad2mosimRobot") ?? SafeName(Path.GetFileName(input.TrimEnd('/', '\\')));
                var season = Arg("-cad2mosimSeason") ?? "Rebuilt";
                // Off by default: the CAD already has the robot's drivetrain and bumpers (issue #4).
                bool showMosim = Environment.GetCommandLineArgs().Contains("-cad2mosimShowMosimDrivetrain");
                var report = Build(input, SafeName(robot), season, showMosim);
                Debug.Log(report);
                var reportPath = Arg("-cad2mosimReport");
                if (reportPath != null) File.WriteAllText(reportPath, report);
                EditorApplication.Exit(0);
            }
            catch (StudentError e)
            {
                Debug.LogError("cad2mosim: " + e.Message);
                EditorApplication.Exit(2);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        // ---- the build ----

        static string Build(string inputFolder, string robot, string season, bool showMosimDrivetrain)
        {
            var report = new StringBuilder();
            report.AppendLine("=== cad2mosim report ===");
            report.AppendLine($"robot: {robot}   season folder: {season}   input: {inputFolder}");

            var placementPath = Path.Combine(inputFolder, "placement.json");
            if (!File.Exists(placementPath))
                throw new StudentError($"I can't find placement.json in {inputFolder}. Run the cad2mosim converter first, " +
                                       "then point me at its output folder.");
            var placementText = File.ReadAllText(placementPath);
            var placement = JsonUtility.FromJson<Placement>(placementText);
            if (placement?.@base == null || string.IsNullOrEmpty(placement.@base.file))
                throw new StudentError("placement.json has no \"base\" part. Make it again with the cad2mosim converter.");
            var components = placement.components ?? Array.Empty<PlacementComponent>();

            foreach (var c in components)
            {
                if (c.type != "prismatic")
                    throw new StudentError($"Joint {c.joint} is a {c.type} joint. This version only builds elevators " +
                                           "(prismatic joints). Arms come next.");
                if (c.parent_component != null && c.parent_component != "")
                    throw new StudentError($"Joint {c.joint} rides on another mechanism ({c.parent_component}). " +
                                           "This version only builds mechanisms attached straight to the robot.");
                var dir = V(c.travel_direction_unity);
                if (Vector3.Angle(dir, Vector3.up) > 0.5f)
                    throw new StudentError($"Elevator {c.joint} doesn't travel straight up (direction {dir}). " +
                                           "This version only builds vertical elevators.");
            }

            // 1. Copy the .dae parts into MoSim's assembly library, named <robot>_<file> so robots don't collide.
            Directory.CreateDirectory(AssemblyFolder);
            var baseAsset = ImportPart(inputFolder, placement.@base.file, robot, report);
            var componentAssets = components.Select(c => ImportPart(inputFolder, c.file, robot, report)).ToArray();

            // 2. Check what Unity's Collada importer did to the axes (see docs/findings.md).
            report.AppendLine("--- importer check (asset root space vs. file frame) ---");
            CheckImport(baseAsset, placementText, placement.@base.file, report);
            for (int i = 0; i < components.Length; i++)
                CheckImport(componentAssets[i], placementText, components[i].file, report);

            // 3. Build the robot hierarchy.
            var root = new GameObject(robot);
            try
            {
                var frame = root.AddComponent<BuildFrame>();

                var baseHolder = new GameObject("CAD Base");
                baseHolder.transform.SetParent(root.transform, false);
                AddAssembly(baseHolder, baseAsset);

                for (int i = 0; i < components.Length; i++)
                    BuildElevatorFor(root, components[i], componentAssets[i]);

                // 4. Let MoSim's builders generate what they normally make in the Editor (drivetrain, modules,
                //    frame, bumpers), so the saved prefab can drive without being opened and re-saved by hand.
                RunEditorGeneration(root, report);

                // 4b. The CAD already has the robot's drivetrain and bumpers, so MoSim's would show up twice (issue #4).
                //     Keep MoSim's for driving and collisions, size its frame so its bumpers sit where the CAD's do,
                //     and hide its meshes.
                var cadFootprint = CadFootprint(root.transform.Find("CAD Base"), root.transform, report);
                FitFrameToCad(root, frame, cadFootprint, report);
                if (showMosimDrivetrain)
                    report.AppendLine("MoSim's drivetrain meshes: shown (-cad2mosimShowMosimDrivetrain)");
                else
                    report.AppendLine($"MoSim's drivetrain meshes: hidden ({SetDrivetrainVisible(root, false)} renderers turned off; " +
                                      "colliders and swerve modules kept)");

                // 5. Report the hierarchy and where everything ended up.
                report.AppendLine("--- hierarchy (local position / rotation) ---");
                DumpHierarchy(root.transform, 0, report);
                report.AppendLine("--- bounds in the robot frame (Unity: +X right, +Y up, +Z front, per MoSim's swerve code) ---");
                ReportBounds("CAD Base", root.transform.Find("CAD Base"), report);
                foreach (var c in components)
                {
                    var stage1 = root.transform.Find($"{ElevatorName(c)}/Stage1");
                    ReportBounds($"{c.joint} at set point 0", stage1, report);
                    stage1.localPosition = new Vector3(0, c.travel_m, 0);
                    ReportBounds($"{c.joint} at {c.travel_m} m", stage1, report);
                    stage1.localPosition = Vector3.zero;
                }
                ReportBounds("whole robot", root.transform, report);
                ReportFloor(root, report);

                // 6. Save it where MoSim's GameManager looks: Resources/Robots/<season>/.
                var seasonFolder = $"{RobotsFolder}/{season}";
                Directory.CreateDirectory(seasonFolder);
                var prefabPath = $"{seasonFolder}/{robot}.prefab";
                bool existed = File.Exists(prefabPath);
                EditorUtility.SetDirty(root);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok) throw new Exception("Unity couldn't save " + prefabPath);
                AssetDatabase.SaveAssets();
                report.AppendLine($"--- prefab {(existed ? "replaced" : "written")}: {prefabPath} ---");

                // 7. Read the saved file back and check it has what MoSim needs to play.
                CheckSavedPrefab(prefabPath, report, showMosimDrivetrain, cadFootprint);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            AssetDatabase.SaveAssets();
            report.AppendLine("=== end cad2mosim report ===");
            return report.ToString();
        }

        static GameObject ImportPart(string inputFolder, string file, string robot, StringBuilder report)
        {
            var src = Path.Combine(inputFolder, file);
            if (!File.Exists(src))
                throw new StudentError($"placement.json lists {file}, but it isn't in {inputFolder}. " +
                                       "Copy the whole converter output folder, not just some files.");
            var dst = $"{AssemblyFolder}/{robot}_{file}";
            bool existed = File.Exists(dst);
            File.Copy(src, dst, true);
            AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
            var importer = (ModelImporter)AssetImporter.GetAtPath(dst);
            ApplyUrpMaterials(importer, robot, report);
            report.AppendLine($"part {(existed ? "replaced" : "added")}: {dst}  (useFileScale {importer.useFileScale}, " +
                              $"fileScale {importer.fileScale}, globalScale {importer.globalScale}, " +
                              $"bakeAxisConversion {importer.bakeAxisConversion})");
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(dst);
            if (asset == null) throw new Exception("Unity didn't import " + dst + " as a model.");
            return asset;
        }

        static void AddAssembly(GameObject holder, GameObject asset)
        {
            var assembly = holder.AddComponent<BuildAssembly>();
            var so = new SerializedObject(assembly);
            so.FindProperty("assemblies.selectedName").stringValue = asset.name;
            so.FindProperty("scaleFix").boolValue = false; // our files are already in meters
            so.ApplyModifiedPropertiesWithoutUndo();
            // The same fields BuildAssembly.Update sets for the chosen part, so the prefab is complete before Update runs.
            assembly.Part = asset;
            assembly.PartName = "Assembly";
            assembly.LoadedPartLocation = Vector3.zero;
            assembly.LoadedPartRotation = Quaternion.identity;
            assembly.LoadedPartScale = Vector3.one;
            // Spawn it the way GeneratePart.run does; GeneratePart.Startup finds it again by name.
            var spawned = UnityEngine.Object.Instantiate(asset, holder.transform);
            spawned.name = "Assembly";
            spawned.transform.localPosition = Vector3.zero;
            spawned.transform.localRotation = Quaternion.identity;
            spawned.transform.localScale = Vector3.one;
            // Re-run OnEnable so GeneratePart.Startup finds the part we just spawned instead of making a second one.
            assembly.enabled = false;
            assembly.enabled = true;
        }

        static string ElevatorName(PlacementComponent c) => c.joint.StartsWith("j_") ? c.joint.Substring(2) : c.joint;

        static void BuildElevatorFor(GameObject root, PlacementComponent c, GameObject asset)
        {
            var elevator = new GameObject(ElevatorName(c));
            elevator.transform.SetParent(root.transform, false);
            elevator.transform.localPosition = V(c.position_unity_m);

            var build = elevator.AddComponent<Buildelevator>();
            var so = new SerializedObject(build);
            so.FindProperty("units").enumValueIndex = (int)Units.Meter;
            so.FindProperty("model").boolValue = false;   // the CAD supplies the look
            so.FindProperty("carriage").boolValue = false;
            so.FindProperty("stages").intValue = 1;
            var weights = so.FindProperty("stageWeights");
            weights.arraySize = 1;
            weights.GetArrayElementAtIndex(0).floatValue = 5; // MoSim's default stage mass, kg

            var points = new (string name, float point, ControllerInputs pad, KeyboardInputs key)[]
            {
                ("Stow", 0f, ControllerInputs.B, KeyboardInputs.D1), // not A: Builder.inputactions binds keyboard a to A and to strafe left
                ("Middle", c.travel_m / 2f, ControllerInputs.X, KeyboardInputs.D2),
                ("High", c.travel_m, ControllerInputs.Y, KeyboardInputs.D3),
            };
            var sp = so.FindProperty("setPoints");
            sp.arraySize = points.Length;
            for (int i = 0; i < points.Length; i++)
            {
                var e = sp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("setpointName").stringValue = points[i].name;
                e.FindPropertyRelative("controlType").enumValueIndex = (int)ControlType.LastPressed;
                e.FindPropertyRelative("persist").boolValue = false;
                e.FindPropertyRelative("point").floatValue = points[i].point;
                e.FindPropertyRelative("shouldScaleToUnits").boolValue = true;
                e.FindPropertyRelative("units").enumValueIndex = (int)Units.Meter;
                e.FindPropertyRelative("controllerButton").enumValueIndex = (int)points[i].pad;
                e.FindPropertyRelative("keyboardButton").enumValueIndex = (int)points[i].key;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            // Buildelevator finds Stage0..StageN by name (Buildelevator.Startup); stage 0 is stationary.
            for (int s = 0; s <= 1; s++)
            {
                var stage = new GameObject("Stage" + s);
                stage.transform.SetParent(elevator.transform, false);
            }
            var holder = new GameObject(c.joint);
            holder.transform.SetParent(elevator.transform.Find("Stage1"), false);
            AddAssembly(holder, asset);
            // Buildelevator.Startup ran when the component was added, with the default 2 stages and no Stage objects.
            // Re-run it now so its first Update finds Stage0/Stage1 instead of creating new ones.
            build.enabled = false;
            build.enabled = true;
        }

        // ---- MoSim's edit-mode generation, run headless ----

        // BuildFrame, BuildBumper, BuildAssembly and Buildelevator generate their objects in Update ([ExecuteAlways]),
        // and GeneratePart spawns parts from InvokeRepeating(run). Neither runs in batch mode, and opening the prefab
        // in the Editor runs them but doesn't mark it dirty, so nothing gets saved. Call the same methods here until the
        // hierarchy stops changing (MoSimBuilder 2c1a4130).
        static void RunEditorGeneration(GameObject root, StringBuilder report)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var run = typeof(GeneratePart).GetMethod("run", flags)
                      ?? throw new Exception("MoSim's GeneratePart has no run() method any more; this builder needs updating.");
            var builderTypes = new[] { typeof(BuildFrame), typeof(BuildBumper), typeof(BuildAssembly), typeof(Buildelevator) };
            int last = -1, stable = 0, pass = 0;
            for (; pass < 20 && stable < 2; pass++)
            {
                foreach (var t in builderTypes)
                {
                    var update = t.GetMethod("Update", flags | BindingFlags.DeclaredOnly)
                                 ?? throw new Exception($"MoSim's {t.Name} has no Update() method any more; this builder needs updating.");
                    foreach (var b in root.GetComponentsInChildren(t, true)) update.Invoke(b, null);
                }
                foreach (var g in root.GetComponentsInChildren<GeneratePart>(true)) run.Invoke(g, null);
                int count = root.GetComponentsInChildren<Transform>(true).Length;
                stable = count == last ? stable + 1 : 0;
                last = count;
            }
            if (stable < 2) throw new Exception("MoSim's builders kept adding objects after 20 passes.");
            report.AppendLine($"generation: {pass} passes, {last} objects");
        }

        // ---- materials ----

        // MoSim renders with URP, and Collada materials import on the built-in Standard shader, which URP draws
        // magenta. Make one URP Lit material per CAD color and remap the model's materials to them.
        static void ApplyUrpMaterials(ModelImporter importer, string robot, StringBuilder report)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit")
                      ?? throw new Exception("Can't find the shader \"Universal Render Pipeline/Lit\". Is this the MoSimBuilder project?");
            var path = importer.assetPath;
            // Start from the file's own materials: drop remaps from an earlier build.
            var old = importer.GetExternalObjectMap();
            if (old.Count > 0)
            {
                foreach (var key in old.Keys.ToList()) importer.RemoveRemap(key);
                importer.SaveAndReimport();
            }
            var folder = $"Assets/cad2mosim/Generated/{robot}";
            Directory.CreateDirectory(folder);
            var embedded = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().ToArray();
            int translucent = 0;
            foreach (var m in embedded)
            {
                var color = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                if (color.a < 0.99f) translucent++;
                color.a = 1f; // CAD parts render opaque
                var matPath = $"{folder}/{Path.GetFileNameWithoutExtension(path)}_{SafeName(m.name)}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(lit);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                mat.shader = lit;
                mat.SetColor("_BaseColor", color);
                mat.SetFloat("_Smoothness", 0.3f);
                EditorUtility.SetDirty(mat);
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), m.name), mat);
            }
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();
            report.AppendLine($"  {embedded.Length} CAD colors -> URP Lit materials in {folder}" +
                              (translucent > 0 ? $" ({translucent} were see-through in the file; made opaque)" : ""));
        }

        // ---- MoSim's drivetrain vs. the CAD's (issue #4) ----

        const float BumperZoneTop = 0.20f; // m above the CAD floor; FRC bumpers sit below this

        /// <summary>The CAD's bumper footprint: the horizontal extent (Unity X, Z) of the CAD base's vertices below
        /// BumperZoneTop, so a part sticking out higher up doesn't count.</summary>
        static Bounds CadFootprint(Transform cadBase, Transform space, StringBuilder report)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var mf in cadBase.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var p = m.MultiplyPoint3x4(v);
                    if (p.y > BumperZoneTop) continue;
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            if (!any) throw new StudentError("The robot's CAD has nothing within 0.2 m of the floor, so I can't find its bumpers. " +
                                             "Check that ascope_origin sits on the floor in Onshape.");
            report.AppendLine($"CAD footprint below {BumperZoneTop} m: width (X) {b.size.x:F4} m, length (Z) {b.size.z:F4} m, " +
                              $"center ({b.center.x:F4}, {b.center.z:F4})");
            if (Mathf.Abs(b.center.x) > 0.01f || Mathf.Abs(b.center.z) > 0.01f)
                report.AppendLine("  warning: the CAD's bumpers aren't centered on ascope_origin; MoSim's frame is, so they'll be offset by the center above.");
            return b;
        }

        /// <summary>The horizontal extent of MoSim's bumper colliders, computed from their shapes (works on prefab
        /// contents too, where physics bounds aren't updated).</summary>
        static Bounds BumperFootprint(Transform root)
        {
            var bumpers = root.Find("driveTrain/bumpers");
            if (bumpers == null) throw new Exception("BuildFrame made no driveTrain/bumpers.");
            bool any = false;
            var b = new Bounds();
            foreach (var c in bumpers.GetComponentsInChildren<Collider>(true))
            {
                Bounds local;
                switch (c)
                {
                    case BoxCollider box: local = new Bounds(box.center, box.size); break;
                    case MeshCollider mesh when mesh.sharedMesh != null: local = mesh.sharedMesh.bounds; break;
                    case SphereCollider sph: local = new Bounds(sph.center, Vector3.one * sph.radius * 2); break;
                    case CapsuleCollider cap: local = new Bounds(cap.center, Vector3.one * Mathf.Max(cap.radius * 2, cap.height)); break;
                    default: continue;
                }
                var m = root.worldToLocalMatrix * c.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = local.center + Vector3.Scale(local.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            if (!any) throw new Exception("MoSim's bumpers have no colliders.");
            return b;
        }

        /// <summary>Set BuildFrame's frame size (in meters) so its bumpers' outside matches the CAD footprint. The bumper
        /// depth is measured, not assumed: build once at the CAD size, see how far the bumpers reach past the frame,
        /// and shrink the frame by that.</summary>
        static void FitFrameToCad(GameObject root, BuildFrame frame, Bounds cad, StringBuilder report)
        {
            var target = new Vector2(cad.size.x, cad.size.z);
            void SetFrame(Vector2 size)
            {
                var so = new SerializedObject(frame);
                so.FindProperty("units").enumValueIndex = (int)Units.Meter;
                so.FindProperty("frameSize").vector2Value = size;
                so.ApplyModifiedPropertiesWithoutUndo();
                RunEditorGeneration(root, new StringBuilder());
            }
            SetFrame(target);
            var first = BumperFootprint(root.transform);
            var depth = new Vector2((first.size.x - target.x) / 2, (first.size.z - target.y) / 2);
            if (depth.x <= 0 || depth.y <= 0 || depth.x > 0.2f || depth.y > 0.2f)
                throw new Exception($"MoSim's bumpers reach an unexpected {depth.x:F4} / {depth.y:F4} m past the frame.");
            var frameSize = target - 2 * depth;
            SetFrame(frameSize);
            var fit = BumperFootprint(root.transform);
            report.AppendLine($"MoSim frame: {frameSize.x:F4} x {frameSize.y:F4} m (bumpers measured {depth.x:F4} / {depth.y:F4} m deep); " +
                              $"its bumpers now span {fit.size.x:F4} x {fit.size.z:F4} m, the CAD's {target.x:F4} x {target.y:F4} m");
        }

        /// <summary>Turn MoSim's drivetrain meshes (swerve modules, frame tubes, bumpers) on or off. Colliders and
        /// ModuleBehaviour aren't touched, so the robot still drives and collides the same.</summary>
        static int SetDrivetrainVisible(GameObject root, bool visible)
        {
            var dt = root.transform.Find("driveTrain");
            if (dt == null) return 0;
            var renderers = dt.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers) r.enabled = visible;
            return renderers.Length;
        }

        static int EnabledDrivetrainRenderers(Transform root)
        {
            var dt = root.Find("driveTrain");
            return dt == null ? 0 : dt.GetComponentsInChildren<Renderer>(true).Count(r => r.enabled);
        }

        // ---- checks on the saved prefab ----

        static void CheckSavedPrefab(string prefabPath, StringBuilder report, bool showMosimDrivetrain, Bounds cadFootprint)
        {
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var all = saved.GetComponentsInChildren<Transform>(true);
            report.AppendLine($"--- saved prefab check: {new FileInfo(prefabPath).Length / 1024} KB, {all.Length} objects ---");
            var dt = saved.transform.Find("driveTrain");
            var problems = new List<string>();
            foreach (var name in new[] { "driveTrain", "driveTrain/frameModel", "driveTrain/bumpers",
                                         "driveTrain/lf", "driveTrain/rf", "driveTrain/lr", "driveTrain/rr" })
                if (saved.transform.Find(name) == null) problems.Add("missing " + name);
            void Count<T>(string label) where T : Component
            {
                int n = saved.GetComponentsInChildren<T>(true).Length;
                report.AppendLine($"  {label}: {n}");
            }
            Count<ModuleBehaviour>("ModuleBehaviour");
            Count<BuildBumper>("BuildBumper");
            report.AppendLine($"  GeneratePart on driveTrain and frameModel: " +
                              $"{(dt ? dt.GetComponents<GeneratePart>().Length : 0) + (dt && dt.Find("frameModel") ? dt.Find("frameModel").GetComponents<GeneratePart>().Length : 0)}");
            Count<BoxCollider>("BoxCollider");
            Count<MeshCollider>("MeshCollider");
            Count<CapsuleCollider>("CapsuleCollider");
            if (saved.GetComponentsInChildren<ModuleBehaviour>(true).Length != 4) problems.Add("expected 4 ModuleBehaviour");

            // Every renderer must use a URP shader, or it draws magenta.
            var shaders = new SortedDictionary<string, int>();
            int nonUrp = 0;
            foreach (var r in saved.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
            {
                var name = m == null ? "(no material)" : m.shader.name;
                bool urp = m != null && (m.GetTag("RenderPipeline", false) == "UniversalPipeline"
                                         || m.shader.name.StartsWith("Universal Render Pipeline/"));
                if (!urp) { nonUrp++; name += "  <-- NOT URP"; }
                shaders[name] = shaders.TryGetValue(name, out var n) ? n + 1 : 1;
            }
            report.AppendLine("  shaders in use:");
            foreach (var kv in shaders) report.AppendLine($"    {kv.Value,5} x {kv.Key}");
            if (nonUrp > 0) problems.Add($"{nonUrp} material slots don't use a URP shader");

            // Issue #4: one visible drivetrain, and MoSim's bumper colliders where the CAD's bumpers are.
            int shown = EnabledDrivetrainRenderers(saved.transform);
            report.AppendLine($"  MoSim drivetrain renderers enabled: {shown}");
            if (!showMosimDrivetrain && shown > 0) problems.Add($"{shown} of MoSim's drivetrain renderers are still visible");
            var bumpers = BumperFootprint(saved.transform);
            float dx = Mathf.Abs(bumpers.size.x - cadFootprint.size.x), dz = Mathf.Abs(bumpers.size.z - cadFootprint.size.z);
            report.AppendLine($"  bumper colliders vs. CAD bumpers: width off by {dx:F4} m, length off by {dz:F4} m");
            if (dx > 0.01f || dz > 0.01f) problems.Add("MoSim's bumper colliders don't match the CAD's bumpers within 1 cm");

            // Opening the prefab in the Editor runs MoSim's builders again. They should find everything and add nothing.
            var contents = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var reopen = new StringBuilder();
                RunEditorGeneration(contents, reopen);
                int after = contents.GetComponentsInChildren<Transform>(true).Length;
                int shownAfter = EnabledDrivetrainRenderers(contents.transform);
                report.AppendLine($"  reopened and regenerated: {after} objects (saved: {all.Length}), " +
                                  $"{shownAfter} drivetrain renderers enabled (saved: {shown})");
                if (after != all.Length) problems.Add($"reopening the prefab changes it ({all.Length} -> {after} objects)");
                if (shownAfter != shown) problems.Add("reopening the prefab makes MoSim's drivetrain visible again");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
            report.AppendLine(problems.Count == 0 ? "  => OK: drivetrain saved, every renderer on URP" +
                                                    (showMosimDrivetrain ? ", MoSim's drivetrain shown on request" : ", one visible drivetrain")
                                                  : "  => PROBLEMS: " + string.Join("; ", problems));
            if (problems.Count > 0) throw new Exception("The saved prefab failed its check: " + string.Join("; ", problems));
        }

        // ---- checks ----

        static void CheckImport(GameObject asset, string placementText, string file, StringBuilder report)
        {
            var b = MeshBounds(asset.transform, asset.transform);
            report.AppendLine($"{file}: root rotation {asset.transform.localRotation.eulerAngles}, root scale {asset.transform.localScale}");
            report.AppendLine($"  Unity mesh bounds min {F(b.min)} max {F(b.max)}");
            var m = Regex.Match(placementText,
                "\"file\":\\s*\"" + Regex.Escape(file) + "\"[\\s\\S]*?\"bounds_file_frame\":\\s*\\[\\s*\\[([^\\]]*)\\]\\s*,\\s*\\[([^\\]]*)\\]");
            if (!m.Success)
            {
                report.AppendLine("  (placement.json has no file-frame bounds to compare)");
                return;
            }
            var fmin = Floats(m.Groups[1].Value);
            var fmax = Floats(m.Groups[2].Value);
            report.AppendLine($"  file  bounds      min {F(fmin)} max {F(fmax)}");
            var negX = new Bounds();
            negX.SetMinMax(new Vector3(-fmax.x, fmin.y, fmin.z), new Vector3(-fmin.x, fmax.y, fmax.z));
            var same = new Bounds();
            same.SetMinMax(fmin, fmax);
            string verdict = Close(b, negX) && Close(b, same) ? "symmetric in X, so this part can't tell whether X was negated"
                : Close(b, negX) ? "importer NEGATES X (as the spike assumed)"
                : Close(b, same) ? "importer keeps X (the spike's assumption is WRONG)"
                : "importer did something else; compare the numbers above";
            report.AppendLine("  => " + verdict);
        }

        static void ReportBounds(string label, Transform t, StringBuilder report)
        {
            var root = t;
            while (root.parent != null) root = root.parent;
            var b = MeshBounds(t, root);
            // Unity robot frame (+X right, +Y up, +Z front) -> WPILib (+X front, +Y left, +Z up)
            var wmin = new Vector3(b.min.z, -b.max.x, b.min.y);
            var wmax = new Vector3(b.max.z, -b.min.x, b.max.y);
            report.AppendLine($"{label}: Unity min {F(b.min)} max {F(b.max)}  |  WPILib min {F(wmin)} max {F(wmax)}");
        }

        static void ReportFloor(GameObject root, StringBuilder report)
        {
            // The wheels' colliders are what rest on the carpet in Play.
            Physics.SyncTransforms();
            var dt = root.transform.Find("driveTrain");
            var wheels = dt == null ? Array.Empty<Collider>()
                : new[] { "lf", "rf", "lr", "rr" }.Select(n => dt.Find(n)).Where(t => t != null)
                    .SelectMany(t => t.GetComponentsInChildren<Collider>(true)).ToArray();
            if (wheels.Length == 0)
            {
                report.AppendLine("floor: no swerve module colliders found");
                return;
            }
            float wheelMin = wheels.Min(c => c.bounds.min.y);
            var cad = MeshBounds(root.transform.Find("CAD Base"), root.transform);
            report.AppendLine($"floor: swerve module colliders reach y = {F(wheelMin)}; the CAD's lowest point is y = {F(cad.min.y)}. " +
                              $"When the wheels sit on the carpet, the CAD floor (y = 0) is {F(-wheelMin)} m above it.");
        }

        // ---- helpers ----

        static Bounds MeshBounds(Transform t, Transform space)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var mf in t.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                var toSpace = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = toSpace.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            return b;
        }

        static bool Close(Bounds a, Bounds b) =>
            (a.min - b.min).magnitude < 0.002f && (a.max - b.max).magnitude < 0.002f;

        static void DumpHierarchy(Transform t, int depth, StringBuilder report)
        {
            var comps = string.Join(", ", t.GetComponents<Component>()
                .Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name));
            report.AppendLine($"{new string(' ', depth * 2)}{t.name}  pos {F(t.localPosition)} rot {F(t.localEulerAngles)}" +
                              (comps.Length > 0 ? $"  [{comps}]" : ""));
            // Don't list every CAD sub-mesh; one line per spawned part is enough.
            if (t.name == "Assembly")
            {
                report.AppendLine($"{new string(' ', depth * 2 + 2)}({t.GetComponentsInChildren<MeshFilter>(true).Length} meshes)");
                return;
            }
            foreach (Transform child in t) DumpHierarchy(child, depth + 1, report);
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }

        static string SafeName(string s) => Regex.Replace(s, "[^A-Za-z0-9_-]", "_");

        static Vector3 V(float[] a)
        {
            if (a == null || a.Length != 3) throw new StudentError("placement.json has a position or direction without 3 numbers.");
            return new Vector3(a[0], a[1], a[2]);
        }

        static Vector3 Floats(string s)
        {
            var p = s.Split(',').Select(x => float.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray();
            return new Vector3(p[0], p[1], p[2]);
        }

        static string F(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:F4}, {1:F4}, {2:F4})", v.x, v.y, v.z);
        static string F(float f) => f.ToString("F4", CultureInfo.InvariantCulture);
    }
}
