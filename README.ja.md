# Dynein

*[English version here](README.md)*

### **AI時代にこそ、仕様書のように読めるノードグラフを**

Dynein（ダイニン）は、ノードグラフ型プログラミング環境です。

AI がプログラムを書けるようになった今も、どんな仕様にするかを考え、実際にどう動くかを確かめるのは人間です。

実際に動くプログラムそのものを、仕様書のように読めたらどうだろう。
Dynein は、そんなノードグラフを目指して作られました。

<img src="Documentation~/hit-watch.png" alt="Race で敵の行動と被弾の監視を並行して実行するグラフ" width="80%">

敵が行動中に攻撃を受けると、今の行動を中断し、体力が尽きていれば倒れ、残っていればひるみます。

## 特徴
### 用途別に最適化できる
プロジェクトごとにノードや型を拡張し、敵の挙動用、UI フロー用といった用途別に最適化されたセットを作ることができます。その仕様を表現するのに必要なノードだけを用意できます。

### 時間経過を前提とする
各ノードの処理は複数のフレームにまたがることができます。処理が終わってから次のノードへ進むため、時系列にノードを並べるだけで直感的に動作を作ることができます。

### グラフを型として使える
グラフを型とする変数を作ることができるので、別のグラフからメンバを通して値を渡したり、結果を受け取ったりできます。グラフ自体もメンバにできるので、一部の動作だけを差し替えるといったこともできます。

### 割り込みを足しやすい Race
Dynein には、Race という仕組みがあります。複数のグラフを並行して実行し、どれか一つが終了すると残りを停止します。最初に終了したグラフに応じて、その後の処理を分岐できます。

たとえば、敵の攻撃動作とヒット検知を並行して実行します。プレイヤーの攻撃が当たった時点でヒット検知を終了させれば、攻撃動作の途中でもダメージリアクションに移ることができます。別の中断要因が増えた場合は、同じ Race にその検知処理と分岐先を追加するだけです。

### コア仕様は環境に依存しない
現在は Unity 向けに提供しています。コアの仕様は特定の環境に依存しないように設計しており、今後は Unreal Engine、Godot、UniDx などへの移植も計画しています。

Unity ではグラフの編集に Graph Toolkit を使います。保存時に実行用の `.flow` ファイルへ変換するため、グラフを実行する際は Graph Toolkit のバージョン更新の影響を受けにくくなっています。

## 名称の由来
ノードからノードへ一歩ずつ進み、データを運ぶ。細胞内で様々な物質を運ぶモータータンパク質であるダイニンになぞらえて命名されました。

## 動作要件

- Unity **6000.7** 以降(Graph Toolkit はエンジン組み込みモジュールとして同梱)
- [UniTask](https://github.com/Cysharp/UniTask) — 非同期の基盤

UniTask はパッケージ依存として**宣言していません**。別途インストールしてください。

## インストール

`Packages/manifest.json` の既存の `dependencies` に、次の2項目を追加してください。UniTask を導入済みの場合は、Dynein の項目だけを追加します。

```json
{
  "dependencies": {
    "com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11",
    "com.tankenworks.dynein": "https://github.com/nittamas/Dynein-Unity.git#v0.1.0"
  }
}
```

## サンプル

**Four Tempers** を試す場合は、Universal Render Pipeline（URP）を使用する Unity プロジェクトを用意してください。

Dynein を導入したあと、**Window > Package Manager** で Dynein を選び、**Samples** タブで取り込みたいサンプルの **Import** を押してください。プロジェクトの `Assets/Samples/Dynein/` にコピーされます。

### Four Tempers

<img src="Documentation~/four-tempers.png" alt="フライパンで敵を吹き飛ばす" width="60%">

小さなアクションゲームです。4 体の敵が `EnemyTurn` というグラフを共有し、それぞれに違う「性格」のグラフを差し込んでいます。冒頭の図はその簡略版です。ゲームでは、プレイヤーがフライパンを拾ったり壊したりしたときにも敵の行動が中断されます。

Race、サブグラフ、独自ノードの使い方がわかります。遊び方とグラフを読む順番は、サンプルの [README](Samples~/FourTempers/README.ja.md) を参照してください。

取り込んだら `FourTempers.unity` を開いて再生します。

### Basic

変数、算術演算、条件分岐を使った手書きの `.flow` です。

GameObject に `DyneinFlowRunner` を追加し、**Graphs** に要素を一つ追加して、**Graph** に `Sample.flow` を指定します。再生すると、1 秒後に Console に `Dynein: count > threshold` と表示されます。

## ドキュメント

ローカルで読む場合は、`Documentation~/` の [index.ja.html](Documentation~/index.ja.html) をブラウザで開いてください。

- **[はじめに](Documentation~/index.ja.html)** ([English](Documentation~/index.html))
  — Dynein とは何か、特徴とクイックスタート
- **[グラフの使い方](Documentation~/graphs.ja.html)** ([English](Documentation~/graphs.html))
  — 実行順、データの受け渡し、サブグラフと並行処理
- **[ノードリファレンス](Documentation~/nodes.ja.html)** ([English](Documentation~/nodes.html))
  — 標準ノードの用途と主な設定・入出力
- **[C# での実行と拡張](Documentation~/extension.ja.html)** ([English](Documentation~/extension.html))
  — グラフの実行、用途別のノードと型、ファイル形式
- **[コア仕様書](Documentation~/core-spec.ja.html)**
  ([English](Documentation~/core-spec.html)) — Core の規範的定義

## ライセンス

MIT License を採用しています。[LICENSE.md](LICENSE.md) を参照してください。
