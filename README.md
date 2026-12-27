# Dynein

*[日本語版はこちら](README.ja.md)*

### **Node graphs that read like specifications — for the AI era**

Dynein is a node-graph programming environment.

AI can now write code, but it is still up to people to decide what a program should do and verify how it actually behaves.

What if the program itself could be read like a specification?
Dynein was created with that kind of node graph in mind.

<img src="Documentation~/hit-watch.png" alt="Race runs an enemy's behaviour and watches for hits at the same time" width="80%">

A hit interrupts the enemy's current action. If the enemy has any health left, it staggers. Otherwise, it falls.

## Features

### Tailored to the task

Extend nodes and types for each project, and create sets tailored to particular tasks, such as enemy behaviour or UI flows. You can provide only the nodes needed to describe the intended behaviour.

### Designed for time-based behaviour

A node's execution can span multiple frames. Execution moves to the next node only after the current one finishes, so you can build behaviour intuitively by arranging nodes in chronological order.

### Graphs as types

A variable can have a graph as its type. Other graphs can pass values in and retrieve results through its members. Graphs can themselves be members, so individual parts of a behaviour can be replaced.

### Race makes interrupts easy to add

Dynein provides a mechanism called Race. It runs multiple graphs concurrently, stops the remaining graphs when one finishes, and lets you branch according to which graph finished first.

For example, run an enemy's attack behaviour alongside hit detection. If hit detection finishes when the player's attack lands, the enemy can transition to a hit reaction even in the middle of its attack. To handle another interrupt, simply add its detection logic and corresponding branch to the same Race.

### Platform-independent core specification

Dynein is currently available for Unity. The core specification is designed to be independent of any particular platform, with ports to Unreal Engine, Godot, UniDx and others planned.

In Unity, graphs are edited with Graph Toolkit and converted to executable `.flow` files when saved. The runtime is therefore less affected by changes to Graph Toolkit across versions.

## Where the name comes from

Moving one step at a time from node to node, carrying data along the way. Dynein is named after the motor protein that transports various kinds of cargo within a cell.

## Requirements

- Unity **6000.7** or newer (Graph Toolkit ships as a built-in engine module)
- [UniTask](https://github.com/Cysharp/UniTask) — the async foundation

UniTask is **not** declared as a package dependency. Install it separately.

## Installation

Add the following two entries to the existing `dependencies` in `Packages/manifest.json`. If UniTask is already installed, add only the Dynein entry.

```json
{
  "dependencies": {
    "com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11",
    "com.tankenworks.dynein": "https://github.com/nittamas/Dynein-Unity.git#v0.1.0"
  }
}
```

## Samples

For **Four Tempers**, use a Unity project configured for the Universal Render Pipeline (URP).

After installing Dynein, select it in **Window > Package Manager**, open the **Samples** tab and click **Import** next to the sample you want to try. Unity copies it to `Assets/Samples/Dynein/` in your project.

### Four Tempers

<img src="Documentation~/four-tempers.png" alt="A chef sends an enemy flying with a frying pan" width="60%">

In this small action game, four enemies share the `EnemyTurn` graph. Each has a different "temper" graph plugged into it. The graph at the top of this page is a simplified version of `EnemyTurn`. In the game, picking up or breaking a frying pan also interrupts the enemies.

The sample shows how to use Race, subgraphs and custom nodes. See its [README](Samples~/FourTempers/README.md) for how to play and which graphs to read first.

After importing the sample, open `FourTempers.unity` and press Play.

### Basic

A hand-written `.flow` with variables, arithmetic and branching.

Add `DyneinFlowRunner` to a GameObject, add an entry to **Graphs** and assign `Sample.flow` to **Graph**. Press Play. After one second, the Console should show `Dynein: count > threshold`.

## Documentation

To read the documentation locally, open [index.html](Documentation~/index.html) in a browser.

- **[Getting Started](Documentation~/index.html)** ([日本語](Documentation~/index.ja.html))
  — what Dynein is, its features, and a quick start
- **[Using Graphs](Documentation~/graphs.html)** ([日本語](Documentation~/graphs.ja.html))
  — execution order, passing values, subgraphs and concurrency
- **[Node Reference](Documentation~/nodes.html)** ([日本語](Documentation~/nodes.ja.html))
  — what the standard nodes do, their main settings, inputs and outputs
- **[Execution and Extension in C#](Documentation~/extension.html)** ([日本語](Documentation~/extension.ja.html))
  — running graphs, task-specific nodes and types, and the file format
- **[Core Specification](Documentation~/core-spec.html)** ([日本語](Documentation~/core-spec.ja.html))
  — the normative Core definition

## License

MIT. See [LICENSE.md](LICENSE.md).
