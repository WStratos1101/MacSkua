# Copyright, Attribution & Third-Party Licenses

**MacSkua × SKADI Assistant** uses a strict **module-level license separation** between the open-source **MacSkua** host (MIT) and the independent proprietary **SKADI Assistant** partner module (`Modules/SKADI/MacSkua.Skadi.dll`, All Rights Reserved).

## Independent Proprietary Partner Module (All Rights Reserved)

- **SKADI Assistant:** `© 2026 Wstratos & Nguyen Gia Bao. All rights reserved.` (`Bản quyền thuộc về Wstratos và Nguyễn Gia Bảo.`)
- **Canonical Standalone Repository:** [WStratos1101/SKADI](https://github.com/WStratos1101/SKADI)
- **Partnership Model:** **MacSkua × SKADI Assistant** — SKADI Assistant is an independent project owned exclusively by Wstratos & Nguyễn Gia Bảo and is bundled inside official MacSkua release builds as a standalone dynamically loaded binary (`Modules/SKADI/MacSkua.Skadi.dll`).
- **License:** Governed exclusively by [LICENSE-SKADI](LICENSE-SKADI) — **NOT** licensed under MIT or GPL-3.0. The MIT License of MacSkua grants **zero rights** to copy, fork, modify, redistribute, or claim ownership over SKADI Assistant.
- **Technical Boundary:**
  - The public MacSkua source tree contains **no proprietary SKADI implementation** — only the minimal MIT bridge interfaces (`Skua.App.Avalonia/Bridges/Skadi/ISkadiContracts.cs` & `SkadiModuleLoader.cs`).
  - `MacSkua.Skadi.dll` runs strictly in the `.NET` host layer and does **not** link into `MacSkuaPlayer` (GPL-3.0).

## macOS Port Attribution (Open-Source Components)

- **Wstratos & Nguyễn Gia Bảo** — macOS Apple Silicon (`arm64` + Metal) & Intel (`x86_64`) port, unified `MacSkua.app` bundle, native Cocoa/Metal IOSurface single-window host, native `.gbot` engine, 1-click updater, and macOS QoS/Scheduler adaptations.
- **No separate copyright is claimed** by Wstratos or Nguyễn Gia Bảo over the upstream Skua, ArrowDev, VibeSkua, Bonxie, Ruffle, or `skua-mugetsu` codebases.

## Upstream Projects & Open-Source Licenses

| Component | Upstream Project | License |
| --- | --- | --- |
| Core Skua framework & AS3 bridge | [auqw/skua](https://github.com/auqw/skua) | MIT License ([LICENSE](LICENSE)) |
| Cross-platform Avalonia UI foundation | [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) | MIT License ([LICENSE](LICENSE)) |
| Multi-client host, OMNISCOPE, Manager & Scheduler | [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua) | MIT License ([LICENSE](LICENSE)) |
| Ruffle/Linux VibeSkua fork (bridge integration & shared tests) | [retr0gr4d3/Bonxie](https://github.com/retr0gr4d3/Bonxie) | MIT License ([LICENSE](LICENSE)) |
| Flash Player engine (`MacSkuaPlayer` core) | [Ruffle](https://github.com/ruffle-rs/ruffle) | MIT / Apache-2.0 |
| Skua ExternalInterface integration for Ruffle | [retr0gr4d3/skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | GPL-3.0 |

## Third-Party Intellectual Property

- AdventureQuest Worlds (AQW) and all associated game assets, servers, and trademarks belong to **Artix Entertainment, LLC**. MacSkua does not bundle or modify game server files.
- Naming inspiration references (such as Skadi / Seaborn from Arknights) remain the property of their respective owners.
