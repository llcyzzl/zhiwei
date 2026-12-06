# zhiwei · 知微

[简体中文](https://github.com/llcyzzl/zhiwei) · **English**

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
| Selection toolbar | Appears next to the cursor after selecting text, never steals focus | ✅ done |
| Open link | A URL selection shows "Open link"; click to open in the default browser | ✅ done |
| Open path | A file/folder path selection shows "Open / Reveal in folder"; exe, bat and scripts are revealed only | ✅ done |
| Search | Zhihu search / global search | ✅ done: switch between Zhihu and global inside the panel |
| Dictionary & translation | Offline dictionary first; long text goes to an online engine and the engine is labeled | ✅ done (ECDICT offline + MyMemory online) |
| Ask Zhihu | Streaming answer + source list + follow-ups | partial: streaming + sources ✅, follow-ups pending |
| Settings | Zhihu Access Secret, engine choice, history toggle, blacklist | partial: Secret entry & storage ✅, rest planned |
| Tray & single instance | Lives in the system tray (left-click opens the main window, right-click menu); a second launch wakes the running instance | ✅ done |

> Version `0.1.0`: the full select → toolbar → result panel flow works, and Zhihu search, streaming answers and online translation are live-tested;
> the Zhihu Access Secret can be entered in Settings and stored in Windows Credential Manager.
> Follow-ups, history and the IAccessible fallback are still on the roadmap.

## Planned features (future versions)

> The features below are **not part of the v0.1 submission**. They are scheduled in the roadmap and will ship version by version; none of them will be mocked or shown as placeholders in the UI before implementation.

**v0.2 (next feature release)**

- **Multi-turn follow-ups**: continue asking inside the Zhihu answer panel with context and sources preserved.
- **History & favorites**: recent actions (local disk cache, **wiped when the app closes**), favorite answers; can be disabled/cleared, never exported or uploaded (D-030).
- **KanShan entry differentiation**: KanShan becomes the brand/companion entry (e.g. deep mode or a welcome state) while "Ask Zhihu" asks directly, so the two entries no longer behave identically.
- **Settings expansion**: translation engine selection/switches, history/cache switch and clearing, blocklist management, launch at login.
- **Selection fallback**: second-level IAccessible fallback for legacy apps without UI Automation.
- **Offline translation**: on-demand local NMT model so whole sentences translate without network.
- **Multi-engine translation**: engine selection with automatic failover.
- **Appearance**: light/dark following the system (dark tokens already defined, not yet enabled).

**v0.3**

- Rich result area: tables and formulas (evaluating WebView2).
- Action plugins: user-defined action packs.
- Knowledge-base retrieval from local documents/notes.

**v1.0**

- Signed installer and auto-update.
- Windows 10 compatibility verification.
- Optional anonymous telemetry (off by default).

## Preview

<table>
<tr>
<td align="center"><img src="assets/screenshots/panel-dict.png" alt="Dictionary card: offline ECDICT" width="380"><br><sub>Dictionary card (offline ECDICT)</sub></td>
<td align="center"><img src="assets/screenshots/panel-translate.png" alt="Online translation card: MyMemory" width="380"><br><sub>Online translation card (MyMemory)</sub></td>
</tr>
<tr>
<td align="center"><img src="assets/screenshots/panel-search.png" alt="Zhihu search card" width="380"><br><sub>Zhihu search card</sub></td>
<td align="center"><img src="assets/screenshots/panel-ask.png" alt="Ask-Zhihu streaming card" width="380"><br><sub>Ask-Zhihu card (streaming + sources)</sub></td>
</tr>
</table>

Settings page (the Secret is stored in Windows Credential Manager):

<img src="assets/screenshots/settings.png" alt="Settings page" width="380">

> Dictionary/translation are real API screenshots; search and ask-Zhihu images are UI mockups rendered by the same controls with sample data (the daily Zhihu quota was exhausted during integration testing).
> You can also preview locally with `zhiwei.exe --panel-demo=translate|dict|search|ask` (development flag).

## Requirements

| Purpose | Requirement |
|---|---|
| Run | Windows 11 x64, [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Build | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Optional | Zhihu [Access Secret](https://developer.zhihu.com/profile) for search and ask-Zhihu; local features work without it |

## Download and run

1. Download `zhiwei-0.1.0-win-x64.exe` from [Releases](https://github.com/llcyzzl/zhiwei/releases) (available once the repository is public; local builds land in `artifacts/`, not committed).
2. Run it. If the .NET 10 Desktop Runtime is missing, Windows shows a prompt — install it and retry.
3. On first launch the settings page opens; optionally paste your Zhihu Access Secret (stored in Windows Credential Manager, never written to a config file).

> The release is a **framework-dependent single-file exe** (currently 0.58MB including the offline dictionary and icon; size depends on the release). It does not bundle the .NET runtime, hence the Desktop Runtime above.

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
.\scripts\smoke-live.ps1 --search 固态电池   # optional: live Zhihu smoke test (network + Secret required)
```

## Usage

1. Select text in any app (Edge/Chrome, WeChat/QQ, Notepad/Word, VS Code, ...).
2. A toolbar appears next to the cursor: link/path actions (when present) → search → dictionary/translate → ask Zhihu → settings/history.
3. Click an action to open the panel; click outside the toolbar or press `Esc` to close. Focus returns to the original window.
4. Ask Zhihu shows the source list and a streaming answer side by side; answers can be copied as Markdown (follow-ups come in a later version).

## Configuration

| Key | Where | Notes |
|---|---|---|
| Zhihu Access Secret | Settings → Credential Manager; `ZHIHU_ACCESS_SECRET` env var for development | Never written to `settings.json`, logs or commits |
| User settings | `%LOCALAPPDATA%\zhiwei\settings.json` | No secret fields |
| Cache / history | `%LOCALAPPDATA%\zhiwei\cache\cache.db` | Cleared when the app exits; leftovers cleaned on next start |

## Data and privacy

- Selected text **leaves the machine only when you trigger an action**; no background uploads, no profiling.
- No telemetry, crash reporting or analytics SDK of any kind.
- History is a local cache, cleared automatically when the app exits; history recording can be disabled in settings.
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

## Roadmap

- [x] Scaffold: layered solution, contracts, unit tests, CI, single-file publish
- [x] Selection: global mouse hook + UIA TextPattern / clipboard fallback (IAccessible second level pending)
- [x] Toolbar window: NOACTIVATE positioning, click execution, outside-click/Esc hiding
- [x] Smart actions: link/path recognition and execution boundaries
- [x] Dictionary and translation: ECDICT offline dictionary + MyMemory online engine + engine labels
- [x] Search and ask Zhihu: Zhihu/global search switch, streaming answers, clickable sources (follow-ups pending)
- [x] Settings page (Zhihu Secret entry/verify/delete), More action entry; history and optional autostart pending
- [x] System tray & single instance (left-click main window, right-click menu, second launch wakes the running instance)
- [ ] `--mock` mode, demo and submission materials

## Contributing

Issues and PRs are welcome: open an Issue describing the scenario or problem first; keep PRs small, buildable and tested; commit messages may be Chinese or English. When using AI assistance, read [`AGENTS.md`](https://github.com/llcyzzl/zhiwei/blob/main/AGENTS.md) first.

## License

[MIT](https://github.com/llcyzzl/zhiwei/blob/main/LICENSE) © 2026 zhiwei contributors

## Open source and third-party notices

- Runtime dependency: .NET 10 / WPF (Microsoft, MIT; provided by the Desktop Runtime that users install, not redistributed in our package).
- Development/test dependencies: .NET SDK, xUnit.net (development only, not distributed).
- Planned embedded data: the ECDICT dictionary (MIT) — once a trimmed dictionary ships, the release will include its copyright and license notice together with a description of modifications.
- Online translation / search services: governed by their own terms of service; they are not open-source code distributions.
- The full list, attribution obligations and pre-release compliance checklist are in [THIRD-PARTY-NOTICES.md](https://github.com/llcyzzl/zhiwei/blob/main/THIRD-PARTY-NOTICES.md).

## Acknowledgements

- Zhihu Open Platform (direct-answer and search APIs)
- Dictionary data: [ECDICT](https://github.com/skywind3000/ECDICT) (MIT)
- Everyone who explored the "select-to-act" interaction before this project.
