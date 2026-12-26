# Four Tempers

*[日本語版はこちら](README.ja.md)*

A small action game. You are a chef in a maze with four enemies, each with a temper of its own. All of them run the same Dynein graph; only the "temper" plugged into it differs.

## How to play

Open `FourTempers.unity` and press Play.

| Input | Action |
| --- | --- |
| Arrow keys / WASD / left stick | Move |
| Space / Enter / gamepad south button | Slam the frying pan on the floor |

- You start with empty hands. A frying pan falls from the sky. Every slam bends it, and the third one breaks it.
- A slam sends enemies flying. They bounce off walls and bowl over other enemies.
- The floor shows where an attack will land. The direction is fixed shortly before the blow: that is the moment to dodge.
- A hit interrupts whatever an enemy is doing, even an attack that is about to land.
- Enemies also hit each other. Corridors are only wide enough for one, so use them to fight one at a time, or to line enemies up for a slam.

The gamepad works with the Input System package. With the old Input Manager, only the keyboard is supported.

| Enemy | Weapon | Hits | Temper |
| --- | --- | --- | --- |
| Hothead (red) | Sword | 2 | Charges at you, pan or no pan. Gets dizzy when its swing misses. |
| Schemer (yellow) | Spear | 2 | Cuts you off. Stays away while you have a pan. |
| Sharpshooter (blue) | Boomerang | 2 | Keeps its distance and throws when it can see you. |
| Scaredy (purple) | Hammer | 2 | Strolls around and sees only what is in front of it, so sneak up from behind. Runs from the pan faster than you can follow, and panics when cornered. |

## Reading the graphs

Open the `.temperflowgraph` files in `Graphs`, in this order:

1. **EnemyTurn** – shared by all enemies. `Race` runs the temper and two watches side by side. When the enemy is hit, or you gain or lose a pan, the temper is interrupted.
2. **Hothead** – the simplest temper. It chases, calls `Attack`, and reads the member `hit` to choose what to do next.
3. **Attack** – the subgraph every temper shares: wind up, strike, remember the result, recover. Each temper passes its own timing with `CallWith`.
4. **Schemer**, **Sharpshooter**, **Scaredy** – the same parts, combined differently. In Scaredy, note how both outputs of `Wander` are used: it saw you, or nothing happened.
5. **PlayStage** – the flow of the game itself: start, clear, game over.

To watch a graph at work, keep its window open in Play mode and select an enemy (or `Game`) in the Hierarchy. The running node is highlighted.

## Reading the code

| File | Contents |
| --- | --- |
| `Scripts/Dynein/TemperFlowSet.cs` | The Flow Set: which types and nodes the graphs may use |
| `Scripts/Dynein/*Nodes.cs` | The nodes made for this game |
| `Scripts/Editor/` | The editor side of the Flow Set: the graph asset and its nodes |
| `Scripts/Enemy.cs`, `Scripts/Game.cs` | Run the graphs and pass variables to them |
| The other files | The game itself. No Dynein there. |

## Things to try

- Change `windUp` or `recovery` in a temper, or the `speed` of a movement node.
- Write another melody in the `PlayTune` nodes of `PlayStage`.
- Open a prefab, such as `Player.prefab` or `Hothead.prefab`, to change the look of a character. The `Paint` component of each part holds its color. You can also change the player during play and drag it from the Hierarchy into the Project; assign the new prefab to **Player Prefab** of `Game`.
- Give an enemy another weapon or another temper in the `Enemy` component of its prefab.
- Create a temper of your own with **Create > Dynein > Four Tempers Flow Graph**, and assign it to **Temper** in the prefab of an enemy.
