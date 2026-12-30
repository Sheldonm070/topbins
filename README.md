# TopBins

[![TopBins banner](screenshots/banner.jpg)](https://sheldon070.itch.io/topbins)

**[Play it in your browser on itch.io](https://sheldon070.itch.io/topbins)**

A 3D penalty shootout made in Unity. Aim, charge the shot, bend the ball, and try to out-think a keeper who learns where you like to shoot.

| | |
| --- | --- |
| ![Main menu](screenshots/game-1.jpg) | ![Taking a penalty](screenshots/game-2.jpg) |
| ![Shot on its way to the corner](screenshots/game-3.jpg) | ![Career mode](screenshots/game-4.jpg) |

## What's in the game

- One player against the CPU, or two players on one device
- Cup and career modes, plus daily challenges
- Five keeper personalities, each with their own tells and bluffs
- Curved shots, power shots and Panenka chips
- Unlockable kits and balls
- Mouse, controller and touch controls

## Controls

| Action | Mouse and keyboard |
| --- | --- |
| Aim | Move the mouse |
| Shoot | Hold left click, release in the gold zone |
| Bend the ball | Mouse wheel, or A and D |
| Dive as the keeper | Click where you want to go |

## Folders

| Folder | What's inside |
| --- | --- |
| [`Assets/Scripts`](Assets/Scripts) | All the game code (C#) |
| [`Assets/Editor`](Assets/Editor) | Tools that build the scene inside Unity |
| [`Assets/Resources/Sfx`](Assets/Resources/Sfx) | Original sound effects |
| [`Assets/Resources`](Assets/Resources) | The shader for text on the stadium boards |
| [`Assets/PhysicsMaterials`](Assets/PhysicsMaterials) | How the ball reacts to grass, posts, net and keeper |
| [`Assets/WebGLTemplates`](Assets/WebGLTemplates) | The web page the browser version runs in |
| [`Assets/Plugins/WebGL`](Assets/Plugins/WebGL) | Phone vibration in the browser |
| [`ProjectSettings`](ProjectSettings), [`Packages`](Packages) | Unity settings and package list |
| [`screenshots`](screenshots) | Pictures for this page |

## Where to look in the code

| File | What it does |
| --- | --- |
| [`PenaltyGame.cs`](Assets/Scripts/PenaltyGame.cs) | The shootout: aiming, shooting, ball flight, the CPU and the game modes |
| [`Hud.cs`](Assets/Scripts/Hud.cs) | Menus, scoreboard and on-screen controls |
| [`Stadium.cs`](Assets/Scripts/Stadium.cs) | The pitch, crowd, lights and stadium effects |
| [`Progress.cs`](Assets/Scripts/Progress.cs) | Career, daily challenges, unlocks and achievements |
| [`SpotKickSceneBuilder.cs`](Assets/Editor/SpotKickSceneBuilder.cs) | Builds the whole game scene from one menu click |

The game was called Spot Kick while it was being made, so some names in the code still use that.

## About this repository

This is the code, not the full Unity project, so it won't run on its own. The characters, animations, stadium, crowd sounds and some textures were made by other people, and their licences don't allow the files to be handed out here. To play the finished game, use the itch.io link at the top.

Made with Unity 6000.6.8f1.

## Credits

- Game design, direction and testing: Sheldon Mascarenhas
- Code, artwork and original sound effects: made with help from Claude (an AI assistant)
- Stadium model: "low-poly football stadium" by Midox (CC BY), used in the game but not included here
- Characters and animations: Mixamo, used in the game but not included here
- Crowd sounds: "Free Crowd Cheering Sounds" by Gregor Quendel, used in the game but not included here
