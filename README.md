# cad2mosim

Bring an Onshape robot into [MoSim Builder](https://github.com/masonmm3/MoSimBuilder), the Unity-based FRC robot simulator, with its moving mechanisms in the right places.

The pipeline has two halves:

1. **cad2ascope** ([FRC1076/cad2ascope](https://github.com/FRC1076/cad2ascope), BSD-3) reads the Onshape URDF export. It finds the moving mechanisms (`j_` mates), puts the robot in the WPILib frame, and reduces the meshes.
2. **cad2mosim** (this repo, GPL-3.0) turns that into MoSim Builder parts. It writes one Collada (`.dae`) model per mechanism, with its origin at the joint, and Unity editor scripts that build the robot prefab with MoSim's own `BuildElevator`, `BuildArm` and `BuildAssembly` components.

Status: **early.** The converter (`src/cad2mosim/`) and the Unity builder (`unity/Editor/Cad2MosimRobotBuilder.cs`) have built one elevator robot in a headless Unity 2023.2.22f1 run. Nobody has pressed Play yet. See [docs/findings.md](docs/findings.md).

Built by FRC Team 1076, Pioneer Robotics: PiHi Samurai.

## In the browser

The web page does the conversion in one step: drop in the zip Onshape exports, and download a zip for MoSim Builder. It all runs in the browser, so the CAD isn't uploaded and nothing needs installing except MoSim Builder itself. **[Directions](docs/web-page.md)** cover the export, the page, and building the robot in Unity.

The page isn't published yet. To run it on your own computer, see [Run the page yourself](docs/web-page.md#run-the-page-yourself).

## Try it (elevator robots)

This is the same conversion from the command line.

You need a MoSimBuilder working copy and Unity **2023.2.22f1**, the version MoSimBuilder pins. Don't open MoSimBuilder in a newer Unity: it would upgrade the project.

1. Convert the cad2ascope robot folder to MoSim parts:

   ```bash
   uv run cad2mosim <cad2ascope robot folder> <out folder>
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

## License

GPL-3.0, because the Unity scripts build on MoSimBuilder's GPL-3.0 classes. See [LICENSE](LICENSE). cad2ascope stays BSD-3, and this repo uses it only through its published output files, never by copying its code.

## AI assistance

cad2mosim was built by [FRC Team 1076 PiHi Samurai](https://github.com/FRC1076) using [Claude Code](https://claude.com/claude-code). It is released under a [GPL-3.0 license](LICENSE), and is free for any team to use. Please don't use cad2mosim if you're uncomfortable using tools built with AI assistance.
