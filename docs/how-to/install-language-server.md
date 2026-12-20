# Install the language server

DotProlog editor features come from the `dotprolog-lsp` language server. The VS Code extension
bundles the server and starts it automatically. Other editors can build the server from this
repository and launch it directly.

## Install in VS Code

Install the extension from the Visual Studio Marketplace. In VS Code, open **Extensions**, search
for `DotProlog`, and install `kidoz.dotprolog`. Or run:

```sh
code --install-extension kidoz.dotprolog
```

VS Code 1.91.0 or newer is required. The extension contains the language server; you do not
install a separate LSP executable or .NET tool. To update an existing installation, use the
**Extensions** view or run:

```sh
code --install-extension kidoz.dotprolog --force
```

If an older locally built VSIX is installed, this replaces it with the Marketplace release. The
[extension guide](https://github.com/kidoz/dotprolog/blob/main/src/DotProlog.VSCode/README.md)
covers local VSIX installation and settings.

Open a `.pl` file in a trusted workspace. The extension starts `dotprolog-lsp` and provides
diagnostics, completion, hover, Outline, definitions, references and rename. In Restricted Mode,
only syntax highlighting, snippets and language configuration are available.

Check server startup and errors with **DotProlog: Show Language Server Output** from the Command
Palette. **DotProlog: Restart Language Server** restarts the bundled server after a configuration
change. **DotProlog: Select Project** selects a `.dplproj`; choose **Loose files** for individual
Prolog sources.

### Requirements

- Marketplace platform packages target Linux x64, Windows x64 and macOS arm64. They include a
  NativeAOT server and need no separately installed .NET runtime for loose files.
- Other platforms use the universal managed package, which requires the .NET 10 runtime.
- Project mode (`.dplproj`) always requires a compatible .NET SDK: SDK 10.0.404 or later for
  `net10.0` projects, or the .NET 11 SDK or later for `net11.0` projects. The extension does not
  install SDKs, restore packages or download servers automatically. Build and restore the project
  before selecting it.
- Language services require Workspace Trust. Browser-only and virtual workspaces are unsupported.

## Use another LSP client

The language server has no separate NuGet package. Build it from the repository with a supported
.NET SDK (10.0.404 or later in the 10.0 series, or SDK 11):

```sh
dotnet build src/DotProlog.LanguageServer
```

Configure the editor's LSP client to launch the built DLL directly. Use an absolute path in the
editor configuration:

```sh
dotnet /absolute/path/to/src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll --mode modern
```

The managed DLL needs the .NET 10 runtime. For project mode, pass the project and configuration:

```sh
dotnet /absolute/path/to/src/DotProlog.LanguageServer/bin/Debug/net10.0/dotprolog-lsp.dll \
    --project /absolute/path/to/App.dplproj --configuration Debug
```

Do not launch the server with `dotnet run`: build output can contaminate the protocol's stdout.
The process expects LSP messages on stdin and is not an interactive prompt. See the
[language server plan](../architecture/language-server.md) for protocol capabilities, project
mode behavior and verification commands.
