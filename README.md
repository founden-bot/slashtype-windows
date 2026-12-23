# Slashtype for Windows

Type `/keyword` in any app and it becomes the snippet's full text. This is the source of the Windows app from [slashtype.co](https://slashtype.co) and the Microsoft Store.

- `src/`: the app (C#, WPF, .NET Framework 4.8, which every Windows 10 and 11 has). `Engine.cs` watches keys and puts the text in, `Clipboard.cs` lends the clipboard and gives it back, `Matcher.cs` says when a keyword expands, `Library.cs` keeps and syncs the snippets.
- `tests/`: types real keys into real apps (a text box, Notepad, Edge) and reads back what they hold.
- `installer/`, `store/`: the installer and the Microsoft Store package.

**Build**: run the `build` workflow. It checks the rules (`Slashtype.exe --self-test`), makes the installer, the Store package and the store's pictures, and types into real apps on Windows Server (x64) and Windows 11 (Arm64). Everything lands on the release named after the run. Raise `VERSION` for a release.

What the app reads: the keys you press, to notice a keyword. It remembers at most the last 96 characters, in memory only, and sends none of it anywhere.

Copyright O-mega Enterprise, Inc. All rights reserved. The source is public so that anyone can check what the app does with the keyboard.
