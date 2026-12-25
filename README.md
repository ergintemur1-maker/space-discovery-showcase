# Space Discovery

A realistic astronomy game in **Unity 6 and C#**, in development. You start on a light-polluted city street with a small telescope, work out what you are looking at, and earn your way to darker skies.

![The street at night](docs/images/street-night.jpg)

| | |
|---|---|
| ![The telescope](docs/images/telescope.jpg) | ![The Moon at 60x](docs/images/moon-60x.jpg) |
| ![A total solar eclipse](docs/images/total-eclipse.jpg) | ![The Milky Way from a dark site](docs/images/milky-way.jpg) |

## What's in it

- The real sky for a real place and time: stars, planets, the Moon and its phases
- Eclipses, meteor showers and satellite passes, worked out from published astronomy
- A telescope that behaves like one: magnification, focus, a mirrored image, colour fringes
- Light pollution that decides what you can see
- Discoveries you have to prove, with a logbook, a star chart and three difficulty modes

## How it was made

I came up with the game, directed the design, play-tested it and decided what goes in. The code was written with **Claude Code** under that direction.

How I keep AI-written work correct:

- **The core has no Unity in it.** `game/Assets/Scripts/Core` is plain C# (`noEngineReferences`), so its tests run in about a minute without opening the editor.
- **Checked against published values.** Positions, eclipses and star data are tested against reference books and catalogues.
- **Sources written down.** Every algorithm, catalogue and texture is listed in [CREDITS.md](CREDITS.md).

## The code

| Path | What |
|---|---|
| `game/Assets/Scripts/Core/` | The rules in plain C#: astronomy, optics, events, discoveries, economy |
| `game/Assets/Scripts/Game/` | The Unity side: sky rendering, telescope, places, screens |
| `game/Assets/UI/` | Screens in UI Toolkit (UXML, USS) |
| `core-tests/` | NUnit tests for the core (about 600) |
| `game/Assets/Tests/` | Unity EditMode tests |
| `tools/`, `art/blender/scripts/` | Python: star catalogue converters, Blender scene scripts |

## Run the tests

With the .NET 9 SDK:

```
cd core-tests
dotnet test
```

One test is skipped on purpose: it waits for a reference file for satellite orbits.

## About this copy

This is a snapshot for job applications, taken in December 2026. The working repo with the full history is private. The scenes, models and large pictures are left out, so the game itself won't open in Unity from here.

All rights reserved: please don't reuse the code. Third-party data and algorithms are under their own terms, listed in [CREDITS.md](CREDITS.md).
