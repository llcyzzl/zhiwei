# zhiwei · 知微

> Ask on the spot: select a word, get the answer.

A lightweight selection assistant for Windows 11: select text in any app, and a focus-less action bar appears next to the cursor — **open link / open path / search / dictionary & translation / ask Zhihu** — without switching windows or interrupting your reading.

![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![License](https://img.shields.io/badge/license-MIT-3DA639)

## Overview

"zhiwei" comes from the Chinese idiom *jiàn wēi zhī zhù* ("from the subtle, know the manifest"). It is a lightweight desktop assistant that focuses on one thing: compressing the chain of **copy → switch window → paste → search → switch back** into a single selection.

- **Focus-less toolbar**: appears next to the cursor and never interrupts the window you are typing in or reading.
- **Ask Zhihu**: answers come from Zhihu's direct-answer API, with **clickable sources that trace back to the specific answer and author**; follow up, compare, and trace every query.
- Smart link and file-path detection, opened in one click.
- Lightweight translation done locally (optional online engines available).
- Single-file exe; local cache is cleared on exit and leaves nothing behind — "I leave as gently as I came."

## Features

| Capability | Notes | Status |
|---|---|---|
| Selection toolbar | Appears next to the cursor after selecting text, never steals focus | 🚧 planned |
| Open link | A URL selection shows "Open link"; click to open in the default browser | 🚧 planned |
| Open path | A file/folder path selection shows "Open / Reveal in folder"; exe, bat and scripts are revealed only | 🚧 planned |
| Search | Zhihu search / global search | 🚧 planned |
| Dictionary & translation | Offline dictionary first; long text goes to an online engine and the engine is labeled | 🚧 planned |
| Ask Zhihu | Streaming answer + source list + follow-ups | 🚧 planned |
| Settings | Zhihu Access Secret, engine choice, history toggle, blacklist | 🚧 planned |

> Version `0.1.0` is the engineering scaffold: layered solution, contracts, unit tests and CI are in place; features land module by module starting with selection.

## Preview

No product screenshots yet. See the interaction design in [`docs/01-产品与交互设计.md`](docs/01-产品与交互设计.md) (Chinese).

## Requirements

| Purpose | Requirement |
|---|---|
| Run | Windows 11 x64, [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Build | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Optional | Zhihu [Access Secret](https://developer.zhihu.com/profile) for search and ask-Zhihu; local features work without it |

## Download and run

1. Download `zhiwei-0.1.0-win-x64.exe` from Releases (available once the repository is public; local builds land in `artifacts/`).
2. Run it. If the .NET 10 Desktop Runtime is missing, Windows shows a prompt — install it and retry.
3. On first launch the settings page opens; optionally paste your Zhihu Access Secret (stored in Windows Credential Manager, never written to a config file).

> The release is a **framework-dependent single-file exe** (scaffold: 0.20MB; the complete build adds the offline dictionary, so size depends on the release). It does not bundle the .NET runtime, hence the Desktop Runtime above.

## Build from source

```powershell
# Restore + build (warnings as errors)
dotnet build zhiwei.slnx -c Release -warnaserror

# Unit tests
dotnet test zhiwei.slnx -c Release

# Single-file publish (output in artifacts/)
dotnet publish src/Zhiwei.App -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o artifacts/
```

Three helper scripts are included (the .NET SDK must be available):

```powershell
.\scripts\check.ps1      # restore + build(warnaserror) + test
.\scripts\package.ps1    # single-file publish to artifacts/
.\scripts\dev-run.ps1    # run the app locally
```

## Usage

1. Select text in any app (Edge/Chrome, WeChat/QQ, Notepad/Word, VS Code, ...).
2. A toolbar appears next to the cursor: link/path actions (when present) → search → dictionary/translate → ask Zhihu → settings/history.
3. Click an action to open the panel; click outside the toolbar or press `Esc` to close. Focus returns to the original window.
4. Ask Zhihu shows the source list and a streaming answer side by side; answers can be followed up and copied as Markdown.

## Configuration

| Key | Where | Notes |
|---|---|---|
| Zhihu Access Secret | Settings → Credential Manager; `ZHIHU_ACCESS_SECRET` env var for development | Never written to `settings.json`, logs or commits |
| User settings | `%LOCALAPPDATA%\zhiwei\settings.json` | No secret fields |
| Cache / history | `%LOCALAPPDATA%\zhiwei\cache\cache.db` | Cleared when the app exits; leftovers cleaned on next start |

## Data and privacy

- Selected text **leaves the machine only when you trigger an action**; no background uploads, no profiling.
- No telemetry, crash reporting or analytics SDK of any kind.
- History is a local cache, cleared on exit by default; it can be switched to be kept in settings.
- Clipboard history is never read; only a short simulated copy is used when capturing a selection, and all original clipboard formats are restored.
- Report security issues privately via Issue or email; do not open a public PoC.

## Project layout

```
zhiwei/
├── src/
│   ├── Zhiwei.App/        # WPF shell: toolbar, panel, settings, tray
│   ├── Zhiwei.Core/       # Pure logic: contracts, recognizers, clients, storage, budget
│   └── Zhiwei.Native/     # The only place allowed to P/Invoke / use COM
├── tests/
│   └── Zhiwei.Core.Tests/ # Unit tests (recognizers, SSE, budget, storage)
├── docs/                  # Design docs (Chinese): product / tech / event / decisions
├── scripts/               # check / package / dev-run
├── .github/workflows/     # GitHub Actions CI
├── AGENTS.md              # Development conventions for humans and AI
└── zhiwei.slnx
```

## Development

```powershell
dotnet build zhiwei.slnx -c Release -warnaserror
dotnet test zhiwei.slnx -c Release
```

- Layering rules: `Zhiwei.Core` must not reference WPF or `Native`; all P/Invoke and COM stay in `Zhiwei.Native`; networking and storage live in Core.
- Explain each commit before pushing; every commit should build on its own.
- CI (GitHub Actions) runs restore → build(warnaserror) → test on every push.
- Design docs (Chinese): product [`docs/01`](docs/01-产品与交互设计.md), tech [`docs/02`](docs/02-技术架构与工程规范.md), event [`docs/03`](docs/03-赛事执行与路线图.md), decisions [`docs/00`](docs/00-决策记录与访谈提纲.md).

## Roadmap

- [x] Scaffold: layered solution, contracts, unit tests, CI, single-file publish
- [ ] Selection: global mouse hook + UIA / IAccessible / clipboard fallback
- [ ] Toolbar window: NOACTIVATE positioning, click execution, outside-click/Esc hiding
- [ ] Smart actions: link/path recognition and execution boundaries
- [ ] Dictionary and translation: offline dictionary + online engine + engine labels
- [ ] Search and ask Zhihu: connectivity, sources, streaming, follow-ups
- [ ] Settings, history, tray, optional autostart
- [ ] `--mock` mode, demo and submission materials

## Contributing

Issues and PRs are welcome: open an Issue describing the scenario or problem first; keep PRs small, buildable and tested; commit messages may be Chinese or English. When using AI assistance, read [`AGENTS.md`](AGENTS.md) first.

## License

[MIT](LICENSE) © 2026 zhiwei contributors

## Open source and third-party notices

- Runtime dependency: .NET 10 / WPF (Microsoft, MIT; provided by the Desktop Runtime that users install, not redistributed in our package).
- Development/test dependencies: .NET SDK, xUnit.net (development only, not distributed).
- Planned embedded data: the ECDICT dictionary (MIT) — once a trimmed dictionary ships, the release will include its copyright and license notice together with a description of modifications.
- Online translation / search services: governed by their own terms of service; they are not open-source code distributions.
- The full list, attribution obligations and pre-release compliance checklist are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Acknowledgements

- Zhihu Open Platform (direct-answer and search APIs)
- Dictionary data: [ECDICT](https://github.com/skywind3000/ECDICT) (MIT)
- Everyone who explored the "select-to-act" interaction before this project.
