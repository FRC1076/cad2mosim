# CLAUDE.md: cad2mosim

cad2mosim brings an Onshape robot into MoSim Builder, the Unity FRC simulator, with its mechanisms moving. It starts from cad2ascope's output. It's built for FRC Team 1076 Pi Hi Samurai and is public. Bill Van Loo, the team's mentor, reviews everything.

## Read first

1. `README.md`
2. `docs/findings.md`: what MoSimBuilder's source and the first spike established, and what's still unverified.
3. `src/cad2mosim/convert.py`: the converter that writes `.dae` parts and a placement file (`tools/mosim_spike.py` is its old command).
4. `docs/web-page.md`: how to use the web page (`web/`, built by `scripts/build-web.py`), run it, and restyle it.

## How we work

- Work on a branch, end each piece of work with a pull request, and wait for Bill's review. Don't merge or tag on your own.
- Don't invent Unity or MoSim behavior. Verify it in MoSimBuilder's source (pin the commit you read), in Unity's docs for the project's Unity version, or in a real Unity run. Record where you confirmed it.
- Ask before installing or uninstalling a Unity Editor or modules, before signing in or out, and before anything that deletes or overwrites project files. Follow the Unity CLI's own guide (`unity skill show`) and read the reference page for a command group before using it.

## Hard rules

- **Licenses.** This repo is GPL-3.0. cad2ascope (FRC1076/cad2ascope) is BSD-3: use it only through its published output files and pinned releases. Never copy its code here, and never copy GPL code into cad2ascope.
- **Never edit an upstream MoSimBuilder checkout in place.** Work in a fork or a working copy that Bill names. Keep our scripts in our own folder, so they're easy to lift out.
- **This repo is public.** Never commit team Onshape URLs or document IDs, robot exports, Unity license files, or anything from `private/`, which is gitignored.
- **The Unity version is pinned.** MoSimBuilder uses 2023.2.22f1. Don't open it in a newer Editor, which would upgrade the project, unless Bill asks for an upgrade test, and then only in a separate copy.
- **Nothing needs admin rights.** The Python side runs with `uv` like cad2ascope.

## Conventions

- **Frames.** cad2ascope's output uses the WPILib robot frame (+X front, +Y left, +Z up, origin on the floor at the frame center). Unity is left-handed and Y-up. Every conversion is written down in `docs/findings.md`, with its verification status.
- **Units:** meters and radians. MoSim's own unit settings are converted at the boundary.
- **Students:** error messages and procedures are written for a ninth-grade CAD student.
