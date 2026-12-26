# 変更履歴

*[English version here](CHANGELOG.md)*

このパッケージの主要な変更をこのファイルに記録する。

形式は [Keep a Changelog](https://keepachangelog.com/ja/1.1.0/) に基づく。

## [0.1.0] - 2026-12-30**

初版リリース。

### Added

- **コアランタイム**(`Dynein`)— `.flow` テキストをイミュータブルで共有可能な
  `GraphDefinition` へコンパイルし、実行する。フローノードは非同期に進み、データノードは
  pull 時に評価される純粋関数。実行時の不備は警告して続行し、警告はノードインスタンス
  ごとに1回だけ出る。
- **オブジェクトモデル** — サブグラフは型である。インスタンスがメンバを持ち、
  `New` / `Call` / `CallWith` / `Spawn` / `Join` / `Cancel` が合成・並行実行・
  ブランチキャンセルを表現する。
- **型システム** — 型名と型変換の両方を1つのレジストリが持つ。
- **標準ノード** — フロー制御、算術、論理、チェーン式比較、型変換。
- **Unity Platform Module**(`Dynein.Unity`)— GameObject / Transform / ベクトル系
  ノードと、コンポーネントからフローを実行する `DyneinFlowRunner`。
- **Graph Toolkit Authoring**(`Dynein.Authoring` / `Dynein.Unity.Authoring`)—
  グラフのビジュアル編集。保存時の `.flow` 自動エクスポート、エクスポート時のメンバ検証、
  最初に繋いだ型への自動適応(`Type = Auto`)を含む。
- **imports** — サブグラフ参照は取り込み時にアセット参照へ解決されるため、ビルド包含も
  実行時解決も手動登録が要らない。
- **サンプル** — 敵が 1 つのグラフを共有する小さなアクションゲーム *Four Tempers* と、
  手書きの `.flow` の *Basic*。
- **ドキュメント**(`Documentation~`)— 全体説明とコア仕様書。英語版と日本語版。

[Unreleased]: https://github.com/nittamas/Dynein/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/nittamas/Dynein/releases/tag/v0.1.0
