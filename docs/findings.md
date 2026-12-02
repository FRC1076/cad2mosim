# Findings so far (2026-12-02)

Everything here was read from MoSimBuilder's repository (default branch `Stable`, commit `2c1a4130`, pushed 2026-05-21), found in the first spike, or measured in a headless Unity 2023.2.22f1 run of `unity/Editor/Cad2MosimRobotBuilder.cs` on 2026-12-02. Each item says where it was confirmed. Items marked **unverified** still need someone to press Play.

## MoSim Builder

- **It's a Unity project, not an app with an importer.** You open it in the Unity Editor and build robots there. It's GPL-3.0 and in beta.
- **Unity version:** `ProjectSettings/ProjectVersion.txt` pins **2023.2.22f1**. That's before Unity 6, so the Unity CLI's live Editor control (the Pipeline package, Unity 6.0 or newer) isn't available on it. Headless batch mode (`unity run` with a C# method) is.
- **A robot is a prefab** in `Assets/Resources/Robots`. The drivetrain comes from `BuildFrame`, set up with its own size settings, not from CAD.
- **Moving mechanisms:** only arms (`BuildArm`) and elevators (`BuildElevator`). Parts move with a mechanism when they're children of its stage object in the hierarchy (`Documentation/BuildMechanism.md`).
- **How `BuildElevator` works** (`Assets/Scripts/Builders/BuildElevator.cs`):
  - It finds child objects named `Stage0` to `StageN`, each holding a `Model<i>`. Stage 0 is stationary.
  - Each moving stage gets a Rigidbody and a `ConfigurableJoint` with only `yMotion` free, so stages slide along the elevator object's **local +Y**.
  - Units: inches, centimeters, meters or millimeters are converted with factors such as 0.0254, so **Unity units are meters**.
  - A cascade elevator's carriage follows its set points, and the other stages follow at fractions of its height.
- **Outside models** (`Documentation/CustomModels.md`, `BuildAssembly.cs`):
  - Put `.dae`, `.fbx` or `.prefab` files in `Assets/Resources/Parts/Assembly`; the docs misspell it "Resouces".
  - `BuildAssembly` lists them in a dropdown and spawns the chosen one with no offset.
  - "Scale Fix" multiplies by 100, for models that arrive in centimeters.
- **The robot's front is Unity local +Z, and right is +X** (source, `2c1a4130`). In robot-relative mode `SwerveController.cs` sets `fwd` = stick up and `str` = stick right. `GenerateSwerveSetpoints` turns pure `fwd` into module angle `atan2(0, fwd)` = 0°, and `ModuleBehaviour.cs` pushes along the wheel's `transform.forward`, which at 0° is the robot's +Z. Pure `str` gives +90°, which is +X. `BuildFrame` agrees: modules `lf` and `rf` sit at +Z, and `lf` at −X. (BuildFrame's frame-tube names `left`/`right` are swapped against this; they're only labels.) **Unverified in Play:** that pushing the stick forward drives toward the CAD's front.
- **Where the wheels touch the floor:** BuildFrame puts the swerve modules at y = 0 under `driveTrain`. The default module (`InvertedCorner`) reaches 0.0508 m below its origin, by both renderer and collider bounds (measured in the headless run). So when MoSim's wheels rest on the carpet, the robot root is about 0.05 m above it.
- **Robot list:** the GameManager lists the prefabs in `Resources/Robots/<season>/` (`LoadMatch.cs`), so the builder writes to `Resources/Robots/Rebuilt/` by default.
- **BuildAssembly picks its part by name** (`assemblies.selectedName`) from everything in `Resources/Parts/Assembly`. The builder names our files `<robot>_<file>.dae` so two robots' `base.dae` don't collide.
- **The builders do their work in `Update` with `[ExecuteAlways]`,** which doesn't run in batch mode. The builder script sets their serialized fields, creates `Stage0`/`Stage1` itself (Buildelevator finds stages by name), and spawns each CAD part as the child `Assembly` the way `GeneratePart.run` does. BuildFrame makes `driveTrain`, the modules and the bumpers the first time the prefab is opened in the Editor.

## The first spike (`tools/mosim_spike.py`)

The input is a cad2ascope robot folder: `manifest.json`, `model.glb` and `model_N.glb`. The spike was run on a real elevator robot with one prismatic `j_elevator`, 1.6256 m of travel, and a 2.01 m tall robot.

- **Output files:**
  - `base.dae` holds the fixed parts, with its origin at `ascope_origin`.
  - Each mechanism gets its own `.dae` in its joint frame: the mesh is transformed by inv(T0), the same frame cad2ascope uses for AdvantageScope's zeroed values.
- **Coordinates:** WPILib (+X front, +Y left, +Z up) → file frame (Y_wpi, Z_wpi, X_wpi), which is right-handed and Y-up. The files declare `Y_UP`, with the Collada default unit of 1 m.
- **Confirmed in Unity 2023.2.22f1:** the Collada importer negates X. `j_elevator.dae`, which isn't symmetric, has file x from −0.1778 to 0.4946 and imports as −0.4946 to 0.1778, with y and z unchanged. The model root has no rotation and scale 1 (`useFileScale` on, `fileScale` 1, `bakeAxisConversion` off). So the robot shows up in Unity as (right, up, front) = (−Y_wpi, Z_wpi, X_wpi), as the spike assumed.
- **Confirmed:** the built prefab's bounds, converted back to WPILib, match cad2ascope's meshes to 0.1 mm: base (−0.4598, −0.4217, −0.0254) to (0.4598, 0.4217, 2.0097), and the elevator part at set point 0 (−0.393, −0.0254, −0.0254) to (0.393, 0.647, 0.4982), the same as `model_0.glb`. At 1.6256 m the elevator part spans z 1.6002 to 2.1237.
- **Heads-up about this robot's CAD:** the elevator part reaches y = 0.647 m, 0.22 m past the base's ±0.42 m. It's like that in cad2ascope's own `model_0.glb` too, so it comes from the export, not from this conversion.
- **Elevator placement:** a `BuildElevator` with Units Meter, Model off, 1 stage and no carriage. Position (−0.1524, 0.0952, 0.0508), rotation 0, set points 0 to 1.6256 m. The mechanism's `.dae` goes under `Stage1` with no offset.
- **Checked:** both files read back with trimesh, at the expected size and with their colors: 46 in the base and 18 in the elevator.
- **Height, measured but unverified in Play:** cad2ascope's floor is y = 0, but MoSim's wheels reach 0.0508 m below the root. So expect the CAD to float about 5 cm above the carpet (about 2.5 cm above its own lowest point, at −0.0254). If Play shows that, lower `CAD Base` and `elevator` by the gap.
- **Not checked:** the triangle count (about 300,000) in a running game, and colliders, since CAD meshes get none.

## Unity on the development Mac

- **The Unity CLI** is at `~/.unity/bin/unity`, version 1.1.0, licensed for Unity Personal. `unity skill show` prints the CLI's own guide for agents.
- **Editors:** Unity 6.6 (6000.6.11f1) and, since 2026-12-02, **2023.2.22f1 arm64** (`unity install 2023.2.22f1`, a 4.2 GB download). Opening MoSim in 6.6 would upgrade the project.
- **Package Manager needs an arm64 git on Apple silicon.** 2023.2.22f1's `UnityPackageManager` is an x86_64 binary, so it runs the x86_64 slice of `/usr/bin/git`. That slice fails to load the arm64-only `libxcrun`, and the git dependency `com.domybest.mybox` doesn't resolve, so Unity exits with code 1. Fix: put the Command Line Tools' arm64-only git first on PATH for the run:
  `PATH=/Library/Developer/CommandLineTools/usr/bin:$PATH ~/.unity/bin/unity run ...` (confirmed 2026-12-02). Opening the Editor from Unity Hub may hit the same problem.
- **The first headless run** imports the whole project into `Library/`, which takes several minutes. Later runs take about a minute.
