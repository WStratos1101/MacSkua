# Attribution, Credits & Third-Party Licenses

**MacSkua** is a community macOS Apple Silicon (`arm64` + Metal) port built directly on top of open-source upstream projects.

## macOS Port Attribution (Credits Only)

- **Wstratos & Nguyễn Gia Bảo** — macOS Apple Silicon (`arm64`) port, unified `MacSkua.app` bundle, native Cocoa/Metal docking bridge, and macOS QoS/Scheduler adaptations.
- **No separate copyright is claimed** by Wstratos or Nguyễn Gia Bảo over the upstream Skua, ArrowDev, VibeSkua, Ruffle, or `skua-mugetsu` codebases. All macOS port additions are contributed under the upstream **MIT License** (and GPL-3.0 where applicable to `MacSkuaPlayer` patches).

## Upstream Projects & Licenses

| Component | Upstream Project | License |
| --- | --- | --- |
| Core Skua framework & AS3 bridge | [auqw/skua](https://github.com/auqw/skua) | MIT License |
| Cross-platform Avalonia UI foundation | [ArrowDev123/Skua](https://github.com/ArrowDev123/Skua) | MIT License |
| Multi-client host, OMNISCOPE, Manager & Scheduler | [NinjaXz/VibeSkua](https://github.com/NinjaXz/VibeSkua) | MIT License |
| Flash Player engine (`MacSkuaPlayer` core) | [Ruffle](https://github.com/ruffle-rs/ruffle) | MIT / Apache-2.0 |
| Skua ExternalInterface integration for Ruffle | [retr0gr4d3/skua-mugetsu](https://github.com/retr0gr4d3/skua-mugetsu) | GPL-3.0 |

## Third-Party Game Intellectual Property

AdventureQuest Worlds (AQW) and all associated game assets, servers, and trademarks belong to **Artix Entertainment, LLC**. MacSkua does not bundle or modify game server files.
