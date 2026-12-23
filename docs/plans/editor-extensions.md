# Editor extensions

The design of the VS Code extension (GXAML-15) and the Visual Studio extension (GXAML-16), both clients of the language server (`src/GodotXaml.LanguageServer`, stdio, no arguments, metadata embedded), and the host of the Visual Studio preview pane (GXAML-17). The settled choices are the owner's; the open ones are asked before the item that needs them is briefed.

## Settled

- **Layout.** Both extensions live in this repo, under `editors/vscode/` and `editors/visualstudio/`, beside the server, so they version and build with it and their packaging reads the release's server zips directly. The repo's gates (`run.ps1`, the hooks, docs lint) learn each extension's toolchain when its skeleton lands.
- **VS Code: the server executable.** One VSIX per platform (`win32-x64`, `win32-arm64`, `linux-x64`, `linux-arm64`, `darwin-x64`, `darwin-arm64`, through `vsce package --target`), each embedding the executable from that platform's release zip, as the language server's packaging decision says ("bundled per platform"). A `godotXaml.server.path` setting overrides the embedded executable. The VSIXs are built after the release's zips are attached, and the macOS executable keeps its executable bit and its notarisation inside the VSIX.
- **VS Code: publishing.** The VS Code Marketplace and Open VSX, from a tag-gated release job whose publisher tokens live in a protected environment, as the `macos-signing` secrets do.
- **VS Code: language registration.** `.xscn` and `.xres` are their own languages, `xscn` and `xres`, coloured by VS Code's built-in XML TextMate grammar, with XML's comment and bracket configuration. Only this extension's language server attaches to them.
- **VS Code: toolchain.** TypeScript with `vscode-languageclient`, under the user-level Node/TypeScript conventions (pnpm, oxlint, oxfmt).
- **Versions.** Each extension's version is the release's (`VersionPrefix` in `Directory.Build.props`), bumped by `tools/pack-release.ps1` with the other version homes, and its packages are built and published by the release that attaches the server zips. An extension-only fix ships in a godot-xaml release.
- **VS Code: settings.** `godotXaml.server.path` (another executable in place of the embedded one) and `godotXaml.trace.server` (the language client's standard message trace), both read by the client alone; the server still takes no arguments and no initialization options.
- **VS Code: branch.** The extension is built on `feat/vscode-extension`, with a draft PR into `main`, and merges once its per-platform packaging is proven.

- **Visual Studio: extension model.** One VSIX in the hybrid model: VisualStudio.Extensibility's APIs with in-process hosting (`VssdkCompatibleExtension`, .NET Framework 4.7.2, `RequiresInProcessHosting`, manifest type `VSSDK+VisualStudio.Extensibility`), Microsoft's documented route for the new SDK's gaps. `LanguageServerProvider` launches the server (it is still experimental, `VSEXTPREVIEW_LSP`, so its use is suppressed by name), a pkgdef-registered TextMate grammar colours the files, and GXAML-17 may host a classic WPF tool window for the live preview image and its click positions, which Remote UI cannot report.
- **Visual Studio: targets.** `InstallationTarget` `[17.14,)` for amd64 and for arm64, so Visual Studio 2022 17.14 and later and Visual Studio 2026 both install it; the VSIX embeds the win-x64 and win-arm64 server executables and picks one by the OS architecture at run time.
- **Visual Studio: branch.** The extension is built on `feat/visual-studio-extension`, with a draft PR into `main`, and merges once its packaging is proven.
- **Visual Studio: document type.** The extension declares its own document type for `.xscn` and `.xres`, based on `LanguageServerProvider.LanguageServerBaseDocumentType`, with brackets and comments from a language configuration.

  A type derived from XML is rejected: VisualStudio.Extensibility allows one base type, so it cannot be expressed, and mapping the files to Visual Studio's XML type most likely never starts the server (microsoft/VSExtensibility#472).
- **Visual Studio: proof before publishing.** Each step is proven by the VSIX build with warnings as errors, unit tests for its pure code and an agent-driven check of the experimental instance. The owner looks at the extension in Visual Studio before its first Marketplace publish.
- **Visual Studio: preview pane without an editor.** When no editor is open for the project (a stale or missing discovery file), the pane falls back to a headless-window Godot run, as godot-mcp's `preview_scene` does.
- **Both: XML editor features.** The files are their own languages, so neither editor's XML support attaches to them. The language server supplies tag auto-close, the matching-tag highlight and folding, once for both editors (GXAML-234). Tag auto-close is on-type formatting, and VS Code's `editor.formatOnType` is off by default, so the VS Code extension turns it on for `xscn` and `xres`.
- **VS Code: extension test.** It runs in CI on ubuntu under `xvfb-run`, in a job that builds the linux-x64 server first, and locally through a `run.ps1` verb.

## Open

- Visual Studio: which TextMate grammar colours the files (GXAML-231): `XML.plist` from Visual Studio's starter kit, its licence unchecked, or an XML grammar the extension carries. No sample shows a pkgdef grammar colouring a document type declared through VisualStudio.Extensibility, so the step starts with that check.
- Visual Studio: Marketplace publishing through `VsixPublisher.exe` with trusted publishing from CI, or with a publisher token (GXAML-233).
