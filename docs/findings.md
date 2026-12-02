# Findings so far (2026-12-02)

Everything here was read from MoSimBuilder's repository (default branch `Stable`, last pushed 2026-05-21) or found in the first spike. Items marked **unverified** still need a Unity session.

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
- **The robot's front:** `SwerveController.cs` maps drive input to `fwd`/`str`, but which Unity axis is the front is **unverified**.

## The first spike (`tools/mosim_spike.py`)

The input is a cad2ascope robot folder: `manifest.json`, `model.glb` and `model_N.glb`. The spike was run on a real elevator robot with one prismatic `j_elevator`, 1.6256 m of travel, and a 2.01 m tall robot.

- **Output files:**
  - `base.dae` holds the fixed parts, with its origin at `ascope_origin`.
  - Each mechanism gets its own `.dae` in its joint frame: the mesh is transformed by inv(T0), the same frame cad2ascope uses for AdvantageScope's zeroed values.
- **Coordinates:** WPILib (+X front, +Y left, +Z up) → file frame (Y_wpi, Z_wpi, X_wpi), which is right-handed and Y-up. The files declare `Y_UP`, with the Collada default unit of 1 m.
- **Assumed, unverified:** Unity's importer negates X when it brings in a right-handed file, so the robot shows up in Unity as (right, up, front) = (−Y_wpi, Z_wpi, X_wpi).
- **Elevator placement:** a `BuildElevator` with Units Meter, Model off, 1 stage and no carriage. Position (−0.1524, 0.0952, 0.0508), rotation 0, set points 0 to 1.6256 m. The mechanism's `.dae` goes under `Stage1` with no offset.
- **Checked:** both files read back with trimesh, at the expected size and with their colors: 46 in the base and 18 in the elevator.
- **Not checked:** the result in Unity; the triangle count (about 300,000) for a game; colliders, since CAD meshes get none.

## Unity on the development Mac

- **The Unity CLI** is at `~/.unity/bin/unity`, version 1.1.0, licensed for Unity Personal. `unity skill show` prints the CLI's own guide for agents.
- **Editors:** Unity Hub was installing Unity 6.6 (6000.6.11f1) on 2026-12-02. MoSim needs 2023.2.22f1, which the CLI can install (`unity install 2023.2.22f1`). Opening MoSim in 6.6 would upgrade the project.
