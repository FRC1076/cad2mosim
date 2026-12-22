# From Onshape to MoSim Builder with the web page

**Who:** any student. **Time:** about 5 minutes for the zip, then about 5 minutes in Unity.

You export the robot from Onshape, drop the zip on the cad2mosim web page, and download a zip for MoSim Builder. The page works inside your browser, so your CAD is never uploaded.

**What moves so far:** elevators that go straight up and down and are mounted straight to the robot. Arms, wrists, rollers, tilted elevators, and elevators that ride on another mechanism are in the model, but stay in the pose you exported. The page lists which is which.

## 1. Get the robot ready in Onshape

You only do this once per robot. If the robot already works with cad2ascope, it's ready.

1. **Add the origin.** On the drivetrain, add a mate connector named `ascope_origin`. Put it at the center of the frame, on the floor (the bottom of the wheels).
   - **X (red)** points to the **front** of the robot.
   - **Y (green)** points to the robot's **left**.
   - **Z (blue)** points **up**.

   If X points the wrong way, the robot drives sideways or backward in MoSim.
2. **Name the elevator.** Give the elevator one **Slider** mate with a name that starts with `j_`, such as `j_elevator`.
3. **Set its limits.** Give that mate a minimum and a maximum. MoSim uses them as the bottom and top of the elevator.

## 2. Export from Onshape

1. Put the robot in the pose you want for the parts that won't move.
2. Right-click the assembly's tab and choose **Export**.
3. Pick **URDF**, geometry **GLTF**, and resolution **Coarse**.
4. Leave **Export rigid subassemblies as a single link** **off**. If it's on, the origin goes missing.
5. Download the zip. Don't unzip it.

## 3. Use the web page

1. Drop the export zip on the page.
2. Type a robot name, such as `Robot2027`. This is the name you'll pick in MoSim. If you leave it blank, the page uses the name in the export.
3. Click **Build the robot**. A full robot takes a minute or two. Keep the tab open.
4. Read **What moves in MoSim**, and check that the pictures look like your robot.
5. Click **Download the robot (zip)**.

If you have an `advantagescope.yaml` for this robot from cad2ascope, open **I have an advantagescope.yaml for this robot** and choose it. The page then uses its settings, such as which parts to leave out.

## 4. Build it in MoSim Builder

You need a [MoSimBuilder](https://github.com/masonmm3/MoSimBuilder) folder and Unity **2023.2.22f1**. Don't open MoSimBuilder in a newer Unity, because that changes the whole project.

**The first time only, add our script:**

1. In your MoSimBuilder folder, open `Assets`. Make a folder named `cad2mosim`, and inside it a folder named `Editor`. Skip this if they're already there.
2. Unzip your download. Copy `unity/Cad2MosimRobotBuilder.cs` into `Assets/cad2mosim/Editor`. Copy just that file, and don't replace the whole `cad2mosim` folder: it also holds your other robots' colors.

**For every robot:**

1. Unzip the download, if you haven't yet.
2. Open MoSimBuilder in Unity. If it's in Play mode, stop it.
3. In the menu bar, choose **cad2mosim > Build Robot From Folder...**
4. Pick the folder with your robot's name, the one with `placement.json` in it. The first build can take a few minutes.
5. Open the scene `Assets/Scenes/FieldScene`. In the GameManager, choose your robot. Then press **Play**.

## 5. Drive it

| Do this | Keyboard | Controller |
| --- | --- | --- |
| Drive | W A S D | left stick |
| Turn | J and L | right stick |
| Elevator down | 1 | B |
| Elevator halfway | 2 | X |
| Elevator all the way up | 3 | Y |

If the robot has more than one elevator, they all move together. On a Mac, connect an Xbox controller over Bluetooth, because Unity doesn't recognize a wired one.

## If something goes wrong

| What you see | What to do |
| --- | --- |
| The page says `ascope_origin` isn't in the export | Export again with **Export rigid subassemblies as a single link** off. If the connector is in a linked document, make a new version there and update the reference first. |
| The page runs out of memory | Export again with **Coarse**, close other tabs, and try again. |
| The page says a mechanism is held in the exported pose | The reason is next to its name. Missing or zero limits can be fixed in Onshape. The other kinds aren't supported yet. |
| There's no **cad2mosim** menu in Unity | Check that the script is in `Assets/cad2mosim/Editor`. Then look in Unity's Console for red errors. |
| Unity says it can't find `placement.json` | You picked the wrong folder. Pick the one inside the unzipped download that has your robot's name. |
| Your robot isn't in the GameManager's list | Check the Console for a message from the build. The robot should be in `Assets/Resources/Robots/Rebuilt`. |
| The robot drives sideways or backward in First Person view | Turn `ascope_origin` so its red X arrow points to the front. Then export again. |

The zip holds your team's CAD. Don't post it, and don't push it to a public repo.

## Run the page yourself

You need [uv](https://docs.astral.sh/uv/), git, and a C++ compiler for the first build. Build the site from this repo:

```bash
uv run python scripts/build-web.py
```

The first build takes several minutes, because it compiles one library for the browser. Then serve it:

```bash
python3 -m http.server 8770 --bind 127.0.0.1 --directory _site
```

Open <http://localhost:8770>. Opening `index.html` as a file doesn't work, because browsers block Python that way.

To skip the compiling next time, keep a copy of `_site/wheels/fast_simplification-….whl` and pass it with `--fs-wheel`.

## Publish it (maintainers)

GitHub Pages serves the site. A maintainer turns it on once, under **Settings > Pages > Source: GitHub Actions**. Then run **Actions > Web page > Run workflow** on `main`. It builds the site, tests it, and publishes it to `https://frc1076.github.io/cad2mosim/`. Nothing is published until someone runs it.

## Change the design

The look is a plain placeholder. The design is all in `web/index.html` and `web/style.css`.

- `web/app.js` finds elements by their `id` only, so keep the ids. Everything else can move or change.
- It shows and hides sections with the `hidden` attribute, and adds the class `over` to `#drop` while a file is dragged over it. It sets no other styles.
- `web/worker.js` and `web/python.js` do the work and never touch the page.
- To see a change without rebuilding, copy the changed file from `web/` into `_site/` and reload.
