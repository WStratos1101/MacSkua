# Copyright, Attribution & Third-Party Licenses

MacSkua uses a **split license** separating the proprietary **SKADI Assistant** component from the open-source upstream/derived MacSkua codebase.

## Proprietary Component (All Rights Reserved)

- **SKADI Assistant:** `© 2026 Wstratos & Nguyen Gia Bao. All rights reserved.` (`Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo.`)
- Canonical standalone repository & launch timestamp: [WStratos1101/SKADI](https://github.com/WStratos1101/SKADI) (`v2.4.0` — `2026-12-27`).
- Governed exclusively by [LICENSE-SKADI](LICENSE-SKADI) — **NOT** licensed under MIT or GPL-3.0.
- Covered paths:
  - `MacSkua.PacketPoC/`
  - `Skua.App.Avalonia/Assets/skadi-icon.png`
  - `Skua.App.Avalonia/Flash/RawTcpFlashUtil.cs`
  - `Skua.App.Avalonia/Models/SkadiSettings.cs`
  - `Skua.App.Avalonia/Services/IUltraBossStrategy.cs`
  - `Skua.App.Avalonia/Services/SkadiAssistEngine.cs`
  - `Skua.App.Avalonia/Services/SkadiAuraSkillCatalog.cs`
  - `Skua.App.Avalonia/Services/SkadiUltraAssist.cs`
  - `Skua.App.Avalonia/Services/UltraSpeakerStrategy.cs`
  - `Skua.App.Avalonia/Views/RawTcpRunnerWindow.axaml`, `RawTcpRunnerWindow.axaml.cs`, `RawTcpSlotItem.cs`
  - `SKADI_GUIDE.md`
- SKADI Assistant runs strictly in the `.NET` host layer and does not link into `MacSkuaPlayer` (GPL-3.0).

## macOS Port Attribution (Open-Source Components)

- **Wstratos & Nguyễn Gia Bảo** — macOS Apple Silicon (`arm64` + Metal) & Intel (`x86_64`) port, unified `MacSkua.app` bundle, native Cocoa/Metal docking bridge, 1-click updater, and macOS QoS/Scheduler adaptations.
- **No separate copyright is claimed** by Wstratos or Nguyễn Gia Bảo over the upstream Skua, ArrowDev, VibeSkua, Ruffle, or `skua-mugetsu` codebases.

## Upstream Projects & Open-Source Licenses

| Component | Upstream Project | License |
| --- | --- | --- |
| Core Skua framework & AS3 bridge | [auqw/skua](https://github.com/auqw/skua) | MIT License ([LICENSE](LICENSE)) |
| Cross-platform Avalonia UI foundation | [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) | MIT License ([LICENSE](LICENSE)) |
| Multi-client host, OMNISCOPE, Manager & Scheduler | [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua) | MIT License ([LICENSE](LICENSE)) |
| Flash Player engine (`MacSkuaPlayer` core) | [Ruffle](https://github.com/ruffle-rs/ruffle) | MIT / Apache-2.0 |
| Skua ExternalInterface integration for Ruffle | [retr0gr4d3/skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | GPL-3.0 |

## Third-Party Intellectual Property

- AdventureQuest Worlds (AQW) and all associated game assets, servers, and trademarks belong to **Artix Entertainment, LLC**. MacSkua does not bundle or modify game server files.
- Naming inspiration references (such as Skadi / Seaborn from Arknights) remain the property of their respective owners.
