# cad2mosim

Bring an Onshape robot into [MoSim Builder](https://github.com/masonmm3/MoSimBuilder), the Unity-based FRC robot simulator, with its moving mechanisms in the right places.

The pipeline has two halves:

1. **cad2ascope** ([FRC1076/cad2ascope](https://github.com/FRC1076/cad2ascope), BSD-3) reads the Onshape URDF export. It finds the moving mechanisms (`j_` mates), puts the robot in the WPILib frame, and reduces the meshes.
2. **cad2mosim** (this repo, GPL-3.0) turns that into MoSim Builder parts. It writes one Collada (`.dae`) model per mechanism, with its origin at the joint, and Unity editor scripts that build the robot prefab with MoSim's own `BuildElevator`, `BuildArm` and `BuildAssembly` components.

Status: **early.** The spike (`tools/mosim_spike.py`) and the Unity builder (`unity/Editor/Cad2MosimRobotBuilder.cs`) have built one elevator robot in a headless Unity 2023.2.22f1 run. Nobody has pressed Play yet. See [docs/findings.md](docs/findings.md).

Built by FRC Team 1076, Pioneer Robotics: PiHi Samurai.

## Try it (elevator robots)

You need a MoSimBuilder working copy and Unity **2023.2.22f1**, the version MoSimBuilder pins. Don't open MoSimBuilder in a newer Unity: it would upgrade the project.

1. Convert the cad2ascope robot folder to MoSim parts:

   ```bash
   uv run tools/mosim_spike.py <cad2ascope robot folder> <out folder>
   ```

2. Copy our Unity script into MoSimBuilder. It goes in `Assets/cad2mosim/`, so none of MoSim's own files change:

   ```bash
   uv run tools/install_into_mosim.py <MoSimBuilder folder>
   ```

3. Build the robot prefab, headless:

   ```bash
   PATH=/Library/Developer/CommandLineTools/usr/bin:$PATH ~/.unity/bin/unity run <MoSimBuilder folder> -- -executeMethod Cad2Mosim.Cad2MosimRobotBuilder.BuildFromCommandLine -cad2mosimInput <out folder> -cad2mosimRobot MyRobot -cad2mosimReport report.txt
   ```

   The `PATH=` part works around a git problem in Unity 2023.2 on Apple-silicon Macs (see [docs/findings.md](docs/findings.md)). The first run imports the whole project and takes several minutes.

   Or open MoSimBuilder in the Editor and use the menu **cad2mosim > Build Robot From Folder...**

   This copies the `.dae` files into `Assets/Resources/Parts/Assembly` as `MyRobot_base.dae` and so on, and writes `Assets/Resources/Robots/Rebuilt/MyRobot.prefab`: a `BuildFrame` drivetrain (generated and saved, ready to drive), the CAD base, and one `BuildElevator` per elevator with its CAD part riding `Stage1`. Each CAD color gets a URP Lit material in `Assets/cad2mosim/Generated/MyRobot/`. The report lists the hierarchy and where every part ended up, then reads the saved prefab back to check the drivetrain and that every renderer uses URP.

4. In the Editor, open the field scene, pick **MyRobot** in the GameManager, and press Play. Drive with W/A/S/D and turn with J/L. Keys 1, 2 and 3 (or B, X and Y on a controller) send the elevator to stow, middle and high. On a Mac, connect an Xbox controller over Bluetooth: a wired one isn't recognized yet.

The robot files contain team CAD. Never commit them here or push them to MoSimBuilder.

## Windows setup

**Untested on Windows so far.** `setup.ps1` sets up a Windows laptop with everything needed to go from a cad2ascope robot folder to pressing Play. It installs for your own Windows account, so it needs no administrator:

- git (Git for Windows, through `winget` with `--scope user`)
- uv (Astral's installer)
- the Unity CLI (Unity's installer, into `%LOCALAPPDATA%\Unity\bin`)
- Unity Editor 2023.2.22f1. If Unity's install folder isn't writable, the Editor goes into `%LOCALAPPDATA%\Unity\Editors`. No extra modules are needed to press Play.
- a MoSimBuilder working copy (upstream `masonmm3/MoSimBuilder`, branch `Stable`, on a local branch `cad2mosim-local`)
- this repo
- our Unity scripts, copied into MoSimBuilder with `tools/install_into_mosim.py`

1. Open PowerShell from the Start menu. Use a normal window, not "Run as administrator".
2. Get the script. Either clone this repo and `cd` into it, or download `setup.ps1` from this repo on GitHub (Raw, then Save).
3. Run it:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1
   ```

   It is safe to run again. Anything already installed is skipped. It never deletes anything and never updates a folder that's already there. The summary at the end lists what it did and what it skipped. If a step needs an administrator, it stops and says to ask a mentor.

By default it puts `MoSimBuilder` next to this repo's folder, or in `%USERPROFILE%\GitHub` if you ran the script on its own. Use `-Root <folder>` to choose another place. Keep it out of OneDrive: Unity's `Library` folder runs to gigabytes.

Two things are yours to decide, so the script only prints the commands:
- signing in to Unity: `unity auth login`
- the free Personal license: `unity license activate --personal --accept-eula`

The script also runs `unity terms accept 2023.2.22f1`, which shows you the Unity Editor Software Terms and asks.

Then follow **Try it** above, with these differences on Windows:
- Drop the `PATH=...` part of the build command. That workaround is only for the Mac's x86_64 Package Manager and `/usr/bin/git`.
- `unity` is on your PATH, so the command is `unity run <MoSimBuilder folder> -- -executeMethod ...`.

One Windows rule: MoSimBuilder needs `com.domybest.mybox` from GitHub. Unity's Package Manager fetches it with the `git` on PATH when the Editor starts. So install git before you first open MoSimBuilder. If the Editor was already open when git arrived, close it, open a new PowerShell window, and start it again.

## License

GPL-3.0, because the Unity scripts build on MoSimBuilder's GPL-3.0 classes. See [LICENSE](LICENSE). cad2ascope stays BSD-3, and this repo uses it only through its published output files, never by copying its code.
