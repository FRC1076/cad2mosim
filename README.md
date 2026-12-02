# cad2mosim

Bring an Onshape robot into [MoSim Builder](https://github.com/masonmm3/MoSimBuilder), the Unity-based FRC robot simulator, with its moving mechanisms in the right places.

The pipeline has two halves:

1. **cad2ascope** ([FRC1076/cad2ascope](https://github.com/FRC1076/cad2ascope), BSD-3) reads the Onshape URDF export. It finds the moving mechanisms (`j_` mates), puts the robot in the WPILib frame, and reduces the meshes.
2. **cad2mosim** (this repo, GPL-3.0) turns that into MoSim Builder parts. It writes one Collada (`.dae`) model per mechanism, with its origin at the joint, and Unity editor scripts that build the robot prefab with MoSim's own `BuildElevator`, `BuildArm` and `BuildAssembly` components.

Status: **early.** A first spike converted one elevator robot (`tools/mosim_spike.py`). It hasn't been tried in Unity yet. See [docs/findings.md](docs/findings.md).

Built by FRC Team 1076, Pioneer Robotics: PiHi Samurai.

## License

GPL-3.0, because the Unity scripts build on MoSimBuilder's GPL-3.0 classes. See [LICENSE](LICENSE). cad2ascope stays BSD-3, and this repo uses it only through its published output files, never by copying its code.
