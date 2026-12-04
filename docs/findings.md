# Findings so far (2026-12-02)

Everything here was read from MoSimBuilder's repository (default branch `Stable`, commit `2c1a4130`, pushed 2026-05-21), found in the first spike, or measured in a headless Unity 2023.2.22f1 run of `unity/Editor/Cad2MosimRobotBuilder.cs` on 2026-12-02. Each item says where it was confirmed. Items marked **unverified** still need someone to press Play.

## Confirmed in Play by Bill (2026-12-02, ElevatorBot, Unity 2023.2.22f1)

- **The robot drives** in Play, and the elevator works. This was after his manual fixes to the first build, which the builder now makes itself (see below).
- **Keyboard drive:** W, A, S and D move (`LeftStick`), and J and L turn (`RightStick` x). These are the bindings in `Assets/Resources/Controls/Builder.inputactions`.
- **The Collada import negates X** (the headless measurement below, now also seen in Play).
- **The rebuilt robot (ElevatorBot2, commit 9f5074b) plays with no hand fixes:** it drives, shows the CAD's real colors (no magenta), and the elevator moves to its set points. Bill pressed Play without opening the prefab first.
- **Performance:** close to 100 FPS on the Rebuilt field. That was with about 300,000 robot triangles, while driving into the fuel, with the scene at about 7 million triangles in all.
- **Height:** the CAD doesn't visibly float or sink, but a 5 cm gap is hard to judge by eye. It's still measured (0.0508 m, below), not confirmed.
- **The drive mode follows the GameManager's camera** (`LoadMatch.cs`, `2c1a4130`): First Person is robot-relative, First Person Reversed is robot-relative and reversed, and Third Person and Driver Station are field-centric. In field-centric mode W drives away from the driver station, whichever way the robot faces. That's what Bill saw, so it doesn't test the robot's front.
- **MoSim's front is Unity +Z, confirmed in Play** (Bill, 2026-12-02, View = First Person, which is robot-relative): holding W drives the robot toward its +Z, where the builder puts cad2ascope's +X.
- **This robot's intake is on its left (WPILib +Y), not its front.** In First Person, W drives forward with the intake on the left side. It's the same in cad2ascope's frame, so cad2mosim is passing the frame through correctly. The cause is upstream. cad2ascope takes the front from the `ascope_origin` mate connector's +X, which the student sets in Onshape and cad2ascope can't check (cad2ascope `docs/PLAN.md` C2, `docs/origin-flip-plan.md`). In this export that +X points 90° away from the intake. The driver camera's connector agrees: `cam_driver_cam` has a 90° yaw, so it looks toward +Y, the intake side. **Bill confirmed on 2026-12-02 that the intake is the front.** The fix is in Onshape: rotate `ascope_origin` **+90° about its own Z axis** (counterclockwise seen from above), so its new +X points where +Y points now, at the intake. Its new +Y is then the old −X, still the robot's left. Then re-export and run cad2ascope, `tools/mosim_spike.py` and the builder again. Nothing in cad2mosim changes. That also fixes AdvantageScope and the robot code's camera pose. The intake facing a side wall at spawn is the same 90° error.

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
- **The robot's front is Unity local +Z, and right is +X** (source, `2c1a4130`). In robot-relative mode `SwerveController.cs` sets `fwd` = stick up and `str` = stick right. `GenerateSwerveSetpoints` turns pure `fwd` into module angle `atan2(0, fwd)` = 0°, and `ModuleBehaviour.cs` pushes along the wheel's `transform.forward`, which at 0° is the robot's +Z. Pure `str` gives +90°, which is +X. `BuildFrame` agrees: modules `lf` and `rf` sit at +Z, and `lf` at −X. (BuildFrame's frame-tube names `left`/`right` are swapped against this; they're only labels.) **Not yet confirmed in Play:** that pushing forward drives toward the CAD's front, with the intake leading.
- **Where the wheels touch the floor:** BuildFrame puts the swerve modules at y = 0 under `driveTrain`. The default module (`InvertedCorner`) reaches 0.0508 m below its origin, by both renderer and collider bounds (measured in the headless run). So when MoSim's wheels rest on the carpet, the robot root is about 0.05 m above it.
- **Robot list:** the GameManager lists the prefabs in `Resources/Robots/<season>/` (`LoadMatch.cs`), so the builder writes to `Resources/Robots/Rebuilt/` by default.
- **BuildAssembly picks its part by name** (`assemblies.selectedName`) from everything in `Resources/Parts/Assembly`. The builder names our files `<robot>_<file>.dae` so two robots' `base.dae` don't collide.
- **The builders do their work in `Update` with `[ExecuteAlways]`,** which doesn't run in batch mode. The builder script sets their serialized fields, creates `Stage0`/`Stage1` itself (Buildelevator finds stages by name), and spawns each CAD part as the child `Assembly` the way `GeneratePart.run` does. - **The drivetrain has to be generated and saved by the builder** (found in Play by Bill, 2026-12-02). The first builder left BuildFrame's generation to the Editor. The prefab then had no `driveTrain`, `lf`/`rf`/`lr`/`rr`, `ModuleBehaviour` or colliders. Play threw `NullReferenceException` at `SwerveController.cs:83` (Start) and `:199` (FixedUpdate), and the robot couldn't drive. Opening the prefab generated the drivetrain, but Unity didn't mark the prefab dirty, so Save stayed greyed out and Auto Save never wrote it. It only saved after a field was edited.
- **What the builder does now** (confirmed headless): it calls `Update` on BuildFrame, BuildBumper, BuildAssembly and Buildelevator, then `GeneratePart.run` (by reflection: they're private or protected), until the hierarchy stops changing. That took 4 passes and gave 240 objects. Then it saves with `PrefabUtility.SaveAsPrefabAsset` and reads the file back. The saved ElevatorBot has `driveTrain`, `frameModel`, `bumpers` and `lf`/`rf`/`lr`/`rr`, with 4 `ModuleBehaviour`, 8 `BuildBumper`, 8 `GeneratePart` on the drivetrain and frame, and 72 box, 4 mesh and 8 capsule colliders. Those are the counts in Bill's hand-saved prefab. Reopening the saved prefab and running the builders again adds nothing (240 → 240), because BuildFrame's `Startup` finds the drivetrain and modules by name.
- **Buildelevator's `Startup` runs when the component is added**, with the default 2 stages and no `Stage` objects. Its first `Update` then makes new `Stage0`/`Stage1` objects next to ours. The builder disables and re-enables the component after creating the stages, so `Startup` finds them. BuildAssembly gets the same treatment so it finds the part we spawned.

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
- **Materials (confirmed headless, 2026-12-02):** MoSim renders with URP (`GraphicsSettings` `m_CustomRenderPipeline`). Collada materials import on the built-in Standard shader, which URP draws magenta (seen in Play by Bill). Also, trimesh names every Collada material `pbrmaterial`, and Unity merges materials with the same name, so each file came in with **one** material and the whole robot would be one color. Fixes:
  - The spike names each material after its diffuse color (`cad_RRGGBB`), so the elevator robot's files now import with 50 and 19 materials.
  - The builder makes one URP Lit material per imported material in `Assets/cad2mosim/Generated/<robot>/`, with `_BaseColor` set from the imported `_Color`, and remaps the model to them (`ModelImporter.AddRemap`).
  - The saved-prefab check lists every renderer's shader. For ElevatorBot that's 105 material slots, all `Universal Render Pipeline/Lit`.
- **Height, measured but unverified in Play:** cad2ascope's floor is y = 0, but MoSim's wheels reach 0.0508 m below the root. So expect the CAD to float about 5 cm above the carpet (about 2.5 cm above its own lowest point, at −0.0254). If Play shows that, lower `CAD Base` and `elevator` by the gap.
- **Not checked:** the triangle count (about 300,000) in a running game, and colliders on the CAD parts. They get none; the drivetrain and bumpers from BuildFrame carry the robot's colliders.

## Controls

- **Set points find their buttons by action name** (`JointController.cs`: `FindAction(controllerButton.ToString())`). The `A` action is bound to the gamepad's South button **and keyboard `a`**, which is also strafe left. So a set point on pad A fires whenever you strafe left on the keyboard (found in Play by Bill, 2026-12-02). Likewise `I` and `K` are both actions and `RightStick` up/down.
- **The builder's set points:** Stow on pad **B** (keyboard `b`) and key **1**; Middle on pad X (`x`) and key 2; High on pad Y (`y`) and key 3. None of these collide with W/A/S/D or I/J/K/L.
- **Wired Xbox Series X|S controller on macOS:** it shows up over USB as VID 1118 (0x045E), PID 2834 (0x0B12), product "Controller", a generic HID gamepad (usage page 1, usage 5) with 19-byte input reports (`ioreg`, 2026-12-02). Input System 1.7.0's macOS Xbox matchers want "Xbox.*Wired Controller" or "Xbox.*Wireless Controller", so the `<Gamepad>` bindings don't apply (reported by Bill). A custom layout would need the button and axis offsets in that 19-byte report, checked by pressing each control. We haven't done that, so there's no layout yet. **Use Bluetooth,** which works unchanged.

## Unity on the development Mac

- **The Unity CLI** is at `~/.unity/bin/unity`, version 1.1.0, licensed for Unity Personal. `unity skill show` prints the CLI's own guide for agents.
- **Editors:** Unity 6.6 (6000.6.11f1) and, since 2026-12-02, **2023.2.22f1 arm64** (`unity install 2023.2.22f1`, a 4.2 GB download). Opening MoSim in 6.6 would upgrade the project.
- **Package Manager needs an arm64 git on Apple silicon.** 2023.2.22f1's `UnityPackageManager` is an x86_64 binary, so it runs the x86_64 slice of `/usr/bin/git`. That slice fails to load the arm64-only `libxcrun`, and the git dependency `com.domybest.mybox` doesn't resolve, so Unity exits with code 1. Fix: put the Command Line Tools' arm64-only git first on PATH for the run:
  `PATH=/Library/Developer/CommandLineTools/usr/bin:$PATH ~/.unity/bin/unity run ...` (confirmed 2026-12-02). Opening the Editor from Unity Hub may hit the same problem.
- **The first headless run** imports the whole project into `Library/`, which takes several minutes. Later runs take about a minute.
- **A headless run needs a current Unity sign-in.** On 2026-12-02, after the Editor had been closed for a while, `unity run` exited with code 1 because of "User token expired" and "No valid Unity Editor license found". Signing in again in Unity Hub fixed it.

## Unity on Windows (`setup.ps1`, not yet run on Windows)

These are checked against sources. Nothing here has been run on a Windows computer yet.

- **Unity CLI:** `irm https://unity.com/install.ps1 | iex` is the Windows line in the CLI's own guide (`unity skill show`, CLI 1.1.0). Reading that script (2026-12-04) shows it installs to `%LOCALAPPDATA%\Unity\bin` and adds that folder to the user PATH (`HKCU\Environment`). No admin needed.
- **Editor without admin:** the CLI reference (`references/editors-install.md`) says the Editor's NSIS installer is manifested `highestAvailable`. So for a standard user it runs unelevated ("the supported unprivileged install"), and it reports any dependencies an admin must finish. `--no-elevate` skips the CLI's elevated helper. On an administrator account the installer can still ask for UAC. The default install folder may not be writable, so `setup.ps1` sets `unity install-path --set %LOCALAPPDATA%\Unity\Editors` when it isn't.
- **Modules:** `unity install 2023.2.22f1 --dry-run --operating-system windows` plans the Editor alone (x86_64, 3.34 GB) with no modules. Pressing Play in the Editor needs no build-target module. Unverified: whether the installer pulls in a Visual C++ runtime that needs an admin.
- **License and terms:** `unity auth login`, then `unity license activate --personal --accept-eula`, or the Hub. `unity terms accept <version>` records the Editor Software Terms, and the reference says to let the user decide. So the script asks the student and never passes `--yes`.
- **uv:** `powershell -ExecutionPolicy ByPass -c "irm https://astral.sh/uv/install.ps1 | iex"`, from docs.astral.sh/uv/getting-started/installation. It installs to `~\.local\bin` and edits the user PATH.
- **git:** winget's `Git.Git` manifest (2.56.1) has `Scope: user` installers. `winget install --id Git.Git --exact --source winget --scope user --silent` uses only flags from Microsoft's winget install docs. Some school images lack winget (App Installer). Then the script stops and asks for a mentor.
- **The macOS git workaround doesn't apply.** It exists because of the x86_64 Package Manager running the macOS `/usr/bin/git`. Windows has no equivalent. The Windows rule comes from Unity 2023.2's manual (upm-git.html): git dependencies need "the Git client (minimum version 2.14.0)" on PATH. MoSimBuilder's `Packages/manifest.json` has one, `com.domybest.mybox`, from `https://github.com/Deadcows/MyBox.git`. An Editor started before git was installed must be restarted from a new shell. No other Windows-specific Package Manager problem was confirmed.
