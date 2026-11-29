# MDK Mod Analyzers

---

The game [Space Engineers](https://store.steampowered.com/app/244850/Space_Engineers/)
(by [Keen Software House](https://www.keenswh.com/), no affiliation) supports
scripting and modding using the C# language, but limited by a built-in whitelist to
protect against dangerous or destructive code. This analyzer aims to inform the
developer when they're trying to use parts of the .NET framework or game API they are
not allowed to use.

_This package is part of the MDK2 project._

---

### Usage:

Simply reference the nuget package in your mod project. It should automatically start
analyzing your project.

Nuget unfortunately does not notify you when there's updates to nuget packages, so
you should check manually now and again, especially after game updates.

### Ignoring paths and folders

`**\*.debug.cs` and `obj\**\*` are ignored by default. To ignore more, edit your project file.
Within the first `<PropertyGroup>`, add

```xml
<Mdk-IgnorePaths>$(Mdk-IgnorePaths)|PathToIgnore\**\*</Mdk-IgnorePaths>
```

Everything in that path, recursively, will now be ignored by the analyzer.
Add multiple patterns with `|`:

```xml
<Mdk-IgnorePaths>$(Mdk-IgnorePaths)|FirstPath\**\*|**\*.debug.cs</Mdk-IgnorePaths>
```

Including the $(Mdk-IgnorePaths) will _add_ to the ignore list rather than replace it.

### Code that builds but fails in the game

Before compiling a mod, the game edits every script file: it adds its own `using` lines at the top and
replaces some old names throughout the text. Code that builds fine in your project can fail or change
in the game because of this, so the analyzer checks for it.

- **MDK07** (error): a name becomes ambiguous in the game. This usually happens in a file with
  `using VRage.Game.ModAPI.Ingame;` that uses a name like `IMyCubeBlock`, which the game's added
  `using VRage.Game.ModAPI;` also provides. Write the full name, add a using alias, or move your
  `using` lines inside the `namespace` block, where they take priority.
- **MDK08** (warning): the file contains text the game replaces, even inside strings and comments.
- **MDK09** (warning): an extension method call where one of the game's added namespaces offers a
  competing method that fits. In the game the call may be ambiguous, or call the other method. Move
  your `using` lines inside the `namespace` block, or call the method you mean through its class.
- **MDK10** (error): the file has an `extern alias`. It must come first in a file, and in the game
  the added `using` lines come before it, so the game will not compile the mod.

---

_Disclaimer:_

_These tools are an independent creation and is not endorsed, sponsored, nor affiliated with Keen Software House.
"Space Engineers" is a trademark of Keen Software House. All trademarks and copyrights used are properties of their
respective owners. The use of "Space Engineers" in these tools is for reference purposes only and does not imply
any association or endorsement._ 

