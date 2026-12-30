# VR Ergonomic Game

A Meta Quest application, built in Unity as part of a master's thesis, that guides office workers through short seated or standing stretching routines. The user faces a virtual mirror in which an animated instructor demonstrates each exercise next to an avatar that follows the user's head and hands. A frame around the mirror turns green while the user's pose matches the instructor's.

## What this repository contains

| Path | Contents |
| `Assets/Scripts/` | Runtime C# scripts |
| `Documentation/exercises.csv` | All exercises with instructions, durations and feedback mode |


| Script | Role |

| `Scripts/ExerciseSessionManager.cs` | Runs a session: exercise order, timer, instructions, accuracy score |
| `Scripts/PoseMatcher.cs` | Compares user and instructor and controls the feedback frame |
| `Scripts/UserAvatarIK.cs` | Drives the user's mirror avatar from the headset and hands |
| `Scripts/HeightCalibrator.cs` | Measures the user's height and arm length |
| `Scripts/PlanarReflection.cs`, `InstructorReflection.cs` | Render the mirror and the instructor's reflection |
| `Scripts/TelemetryManager.cs` | Saves session results as JSON |
| `Editor/GenerateErgonomicAnimations.cs` | Generates the exercise animations from code |

## Exercises

### Seated routine (9 exercises, 570 s)

| # | Exercise | Duration (s) | Feedback mode |
|---|---|---|---|
| 1 | Seated Head Turns | 40 | Head only |
| 2 | Seated Lateral Neck Tilts | 40 | Head only |
| 3 | Seated Arm & Hand Shake-Out | 40 | Joint direction |
| 4 | Wrist & Forearm Flexion Stretch | 90 | Joint direction |
| 5 | Seated Cross-Body Shoulder Pull | 90 | Joint direction |
| 6 | Seated Reverse Shoulder Fly | 60 | Joint direction |
| 7 | Seated Forward Toe Reach | 90 | Joint direction |
| 8 | Shoulder Stretch | 60 | Joint direction |
| 9 | Finger Splay | 60 | Hand openness |

### Standing routine (12 exercises, 570 s)

| # | Exercise | Duration (s) | Feedback mode |
|---|---|---|---|
| 1 | Squats | 60 | Eye-level depth |
| 2 | Overhead Reach & Lateral Bend | 45 | Joint direction |
| 3 | Standing Head Turns | 40 | Head only |
| 4 | Standing Lateral Neck Tilts | 40 | Head only |
| 5 | Toe & Heel Raises | 45 | Eye-level raise |
| 6 | Standing Arm & Hand Shake-Out | 32 | Joint direction |
| 7 | Standing Wrist & Forearm Flexion Stretch | 60 | Joint direction |
| 8 | Standing Cross-Body Shoulder Pull | 60 | Joint direction |
| 9 | Standing Reverse Shoulder Fly | 48 | Joint direction |
| 10 | Standing Hamstring Stretch | 60 | Joint direction |
| 11 | Standing Shoulder Stretch | 40 | Joint direction |
| 12 | Standing Finger Splay | 40 | Hand openness |


Legs and spine are not tracked by the headset, so they are not evaluated.

## Technology

- Unity 6000.3.4f1, Universal Render Pipeline 17.3.0
- Meta XR Core and Interaction SDK 207.0.0, OpenXR 1.16.1
- Unity Test Framework 1.6.0


## Not included

- Environment packs: Nature Starter Kit 1 and 2, Simple Nature Pack, Supercyan Free Forest Sample, Synty Studios, Unity Terrain Sample Assets
- Models in `Assets/MetaAssets`, the `Neck Stretching.fbx` model, TextMesh Pro resources and the terrain
- Voice-over recordings, which `Editor/GenerateVoiceOver.cs` generates on Windows
- Unity's generated folders and local or account-specific settings


## Data and privacy

The repository contains no participant data. 
