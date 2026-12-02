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
                var report = Build(folder, robot, "Rebuilt");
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
                var report = Build(input, SafeName(robot), season);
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

        static string Build(string inputFolder, string robot, string season)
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

                // 4. Save it where MoSim's GameManager looks: Resources/Robots/<season>/.
                var seasonFolder = $"{RobotsFolder}/{season}";
                Directory.CreateDirectory(seasonFolder);
                var prefabPath = $"{seasonFolder}/{robot}.prefab";
                bool existed = File.Exists(prefabPath);
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok) throw new Exception("Unity couldn't save " + prefabPath);
                report.AppendLine($"--- prefab {(existed ? "replaced" : "written")}: {prefabPath} ---");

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
                ReportBounds("whole robot (no drivetrain yet)", root.transform, report);
                ReportFloor(frame, report);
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
                ("Stow", 0f, ControllerInputs.A, KeyboardInputs.D1),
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

        static void ReportFloor(BuildFrame frame, StringBuilder report)
        {
            // BuildFrame.Update puts the swerve modules at local y = 0 under driveTrain. Measure the module prefab
            // itself so we know where the wheels touch the floor relative to the robot root.
            var so = new SerializedObject(frame);
            var moduleType = (ModuleType)so.FindProperty("moduleType").enumValueIndex;
            var module = Resources.LoadAll<GameObject>("Swerve")
                .FirstOrDefault(g => string.Equals(g.name, moduleType.ToString(), StringComparison.OrdinalIgnoreCase));
            if (module == null)
            {
                report.AppendLine($"floor: couldn't find swerve module {moduleType} in Resources/Swerve");
                return;
            }
            var inst = (GameObject)UnityEngine.Object.Instantiate(module);
            Physics.SyncTransforms();
            try
            {
                var rb = MeshBounds(inst.transform, inst.transform);
                var cols = inst.GetComponentsInChildren<Collider>(true);
                string colText = cols.Length == 0 ? "none"
                    : F(cols.Select(c => c.bounds.min.y).Min()) + " (collider min y)";
                report.AppendLine($"floor: swerve module {module.name}: renderer min y {rb.min.y:F4}, colliders: {colText}. " +
                                  "The CAD floor is y = 0; if the wheels reach lower than 0, MoSim's robot rides that much higher.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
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
