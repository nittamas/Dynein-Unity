# Changelog

*[日本語版はこちら](CHANGELOG.ja.md)*

All notable changes to this package are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [0.1.0] - 2026-12-**

Initial release.

### Added

- **Core runtime** (`Dynein`) — compiles `.flow` text into an immutable,
  shareable `GraphDefinition` and executes it. Flow nodes advance
  asynchronously; data nodes are pure functions evaluated on pull. Runtime
  faults warn and continue, once per node instance.
- **Object model** — a subgraph is a type. Instances carry members, and
  `New` / `Call` / `CallWith` / `Spawn` / `Join` / `Cancel` express
  composition, concurrency and branch cancellation.
- **Type system** — a single registry owning both type names and conversions.
- **Standard nodes** — flow control, arithmetic, logic, chained comparison and
  conversion.
- **Unity platform module** (`Dynein.Unity`) — GameObject / Transform / vector
  nodes plus `DyneinFlowRunner` for running a flow from a component.
- **Graph Toolkit authoring** (`Dynein.Authoring`, `Dynein.Unity.Authoring`) —
  visual editing of graphs, with export to `.flow` on save, member validation on
  export, and automatic type adaptation (`Type = Auto`) from the first
  connection made.
- **imports** — subgraph references are resolved to asset references at import
  time, so build inclusion and runtime resolution need no manual registration.
- **Samples** — *Four Tempers*, a small action game whose enemies share one graph,
  and *Basic*, a hand-written `.flow`.
- **Documentation** (`Documentation~`) — an overview and the Core Specification,
  in English and Japanese.

[Unreleased]: https://github.com/nittamas/Dynein/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/nittamas/Dynein/releases/tag/v0.1.0
