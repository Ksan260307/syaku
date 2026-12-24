# しゃくとりの森 — Inchworm Forest

小さな **しゃくとりむし** になって、虫の目から見た大きな世界をのんびり探検する、アニメ調の 3D オープンワールドゲームです。
戦闘はありません。体を「Ω」の字に曲げては伸ばす、本物そっくりの歩き方で、名所と「しずく」を探し、**65 種のいきもの**（と、めったに会えない **レア 7 種**）に会いに行きます。
PC・ゲームパッド・**スマホ／iPad** で、ブラウザから遊べます。

**▶ あそぶ：<https://ksan260307.github.io/syaku/>**

## もくじ

- [あそびかた](#あそびかた)
- [エリア](#エリア)
- [いきもの](#いきもの)
- [開発](#開発)
- [くわしい説明（別のページ）](#くわしい説明別のページ)
- [クレジット](#クレジット)

## あそびかた

### そうさ

| 操作 | キーボード・マウス | ゲームパッド | タッチ（スマホ・iPad） |
| --- | --- | --- | --- |
| すすむ | W A S D / 矢印 | 左スティック | 画面の左側に指を置く（そこにスティックが出る） |
| 見まわす | ドラッグ（Q / R キーでも回転） | 右スティック | 画面の右側をドラッグ |
| ズーム | ホイール | LB / RB | 2本指で広げる・せばめる |
| カメラを後ろへ | X / 中ボタン | R スティック押しこみ | 画面の右側をすばやく 2 回タップ |
| はやく | Shift | RT / B | 「はやく」 |
| 背伸び（方向キーで上半身の向きを変える） | E（長押し） | Y | 「背伸び」 |
| ぴょんと跳ぶ（平らな所） | Space（長押しでためて、高く） | A | 「ぴょんと とぶ」 |
| 糸でおりる / のぼる（がけのふち・ぶら下がり中） | Space（長押しでのぼる） | A | 「糸」 |
| 壁や裏側からはなれて落ちる | Space（落ちる途中でもう一度で糸） | A | 「壁から はなれる」 |
| 糸をねらって発射・たぐり寄せる | F（長押し）/ 右クリック | LT | 「ねらう」 |
| 写真モード | F2 | — | メニューの「写真モード」 |
| いきもの図鑑・きせかえ | B | X | 右上の本のボタン |
| 地図・エリア移動・名所へ移動 | M | View | 右上の地図ボタン |
| メニュー | Esc | Menu | 右上のボタン |
| 窓を閉じる | Esc・窓の外をクリック | B | 「とじる」・窓の外をタップ |

### ゲームのながれ

- 「はじめから」を選ぶと、はじめに **チュートリアル**（練習用の小さな森で、うごかし方をひとつずつ練習）をするか選べます。
- **しずく** を集め、**名所** を見つけます。しずくは、登った先や物のかげにかくれています。
- しゃくとりむしは **どんな面でも這って登れます**（キノコのかさ・切り株の壁・葉っぱの裏・いきものの背中も）。高い所では **糸** でぶら下がって下ります。
- いきものに近づくと **いきもの図鑑** に登録されます。もう一度会うと、しぐさを観察したり、**なかよし**（★1〜5）になれます。
- 集めた数で **きせかえ**（いろ・ぼうし・めがね 30 しゅ）が増えます。
- 見つけた名所へは、**地図から移動**（ファストトラベル）できます。進み具合と設定は、ブラウザに自動で保存されます。
- まだ行ったことがないエリアの名前は「？？？」になります（行くと名前がわかる）。

くわしくは [GUIDE.md](GUIDE.md) へ。

## エリア

木の根のトンネル（山小屋は、とびら。クリスマス村は、光の輪）を通って、となりのエリアへ行けます。

| エリア | ようす | しずく | 名所 | 行き方 |
| --- | --- | ---: | ---: | --- |
| 森 | 大樹と切り株、光るキノコの洞、赤キノコの森 | 45 | 9 | はじまりの場所 |
| 川辺 | 滝のある小川、とびいし、葉っぱの渡し舟 | 30 | 6 | 森の東のトンネル |
| 公園 | すべり台・ブランコ・シーソー・砂場で遊べる | 35 | 10 | 森の西のトンネル |
| 山 | 岩の階段、湧き水の泉、大きな松、山頂の雲海 | 40 | 9 | 川辺の滝の上の奥のトンネル |
| 山小屋 | 人の大きさの丸太小屋。家具が岩山のよう | 30 | 9 | 山の山小屋のとびら |
| 海岸 | 砂浜と波打ちぎわ、大きな巻き貝、磯の潮だまり | 30 | 9 | 川辺の下流のトンネル |
| 神社 | 夕ぐれの鎮守の森。大鳥居・お社・千本鳥居 | 30 | 9 | 公園の北東のトンネル |
| 夜の森 | 月と星の夜。枯れ沢の谷と丸木橋、光る倒木 | 30 | 9 | 神社の奥の宮のうらのトンネル |
| クリスマス村 | 雪のふる夜。大きなツリー・雪だるま・あかりのともる家 | 30 | 9 | 夜の森の星見の丘の、光の輪 |

エリアごとのようす・名所の一覧は [GUIDE.md のエリア](GUIDE.md#エリア) へ。

## いきもの

1 単位 = しゃくとりむしの体長（約 2.5cm）。虫は本物の大きさで、虫より大きな動物は、まわりの物に合わせて小さく描いています（図鑑の大きさは本物）。

| すみか | いきもの |
| --- | --- |
| 森・川辺・公園 | アリ・かたつむり・ちょうちょ・オトシブミ・バッタ・アマガエル・スズメ・カラス・てんとう虫・だんごむし・カブトムシ・アメンボ・トンボ・サワガニ・カワニナ・ホタル・ハエトリグモ・オオカマキリ・ゴマダラカミキリ・ノコギリクワガタ・アオクサカメムシ・ニホントカゲ・モンシロチョウ・アブラコウモリ・アズマモグラ・ケラ・ナナフシ・ゲンゴロウ・ハナカマキリ・ドバト |
| 山 | ライチョウ・ニホンリス・オコジョ・エゾナキウサギ・ハコネサンショウウオ・アサギマダラ・マルハナバチ・オニヤンマ・ヒグラシ・マイマイカブリ |
| 山小屋 | ニホンヤモリ・トビズムカデ・ハサミムシ・イエバエ・ツバメ・ハツカネズミ |
| 海岸 | ヤドカリ・シオマネキ・カモメ・ヒトデ・ウニ・フナムシ |
| 神社 | ホンドギツネ・フクロウ・ホンドタヌキ・オオミズアオ・カナブン・スズムシ・エンマコオロギ |
| 夜の森 | ミノムシ・ザトウムシ・キリギリス・ニホンイノシシ・ウリボウ・シマエナガ（ほかに、ホタル・コウモリ・アマガエル・かたつむり・フクロウ・タヌキ・カブトムシ・コオロギ） |
| クリスマス村 | トナカイ・ユキウサギ・ヨーロッパコマドリ・フユシャク・ニホンヤマネ（ほかに、キツネ・シマエナガ・スズメ・リス） |
| レア（5%） | ヘルメットアリ・スニーカーグモ・カメレオン・ヘラクレスオオカブト・フラミンゴ・ハリネズミ・マンタ |

それぞれのしぐさや動き方は [GUIDE.md のいきもの](GUIDE.md#いきもの) へ。

## 開発

- **エンジン**: Unity 6 (6000.5.4f1) / URP / UI Toolkit / Input System
- **モデル**: Blender 5.2 の Python スクリプトですべてプロシージャル生成（`blender/scripts/`）
- **音**: BGM・環境音・効果音も Python (numpy) で合成（`tools/make_audio.py`）
- **公開**: GitHub Actions → GitHub Pages（WebGL）

### フォルダ構成

```
blender/scripts/       Blender でモデルを生成するスクリプト（*.blend も出力）
blender/tests/         Blender のテスト
tools/                 アイコン・フォント・音の生成、ローカルビルドとテストのスクリプト
unity/                 Unity プロジェクト
  Assets/Art/Models    Blender から出力した FBX
  Assets/Scripts       ゲームのコード（Player / World / Gameplay / UI / Audio / FX）
  Assets/Shaders       トゥーンシェーダーなど
  Assets/UI            UI Toolkit (UXML/USS)・アイコン・フォント・図鑑の絵
  Assets/Editor        プロジェクトの自動セットアップとビルド
  Assets/Tests         EditMode / PlayMode のテスト
docs/                  ビルド済み WebGL（GitHub Pages の公開用）
.github/workflows/     GitHub Pages への自動デプロイ
```

### アセットを作り直す

```powershell
$blender = "C:\Program Files\Blender Foundation\Blender 5.2\blender.exe"
foreach ($s in "forest_kit", "creatures", "park_kit", "mountain_kit", "hut_kit", "wear_kit", "coast_kit", "shrine_kit", "night_kit", "xmas_kit") {
    & $blender -b --factory-startup --python "blender/scripts/build_$s.py"
}
python tools/make_icons.py
python tools/make_fonts.py   # ゲーム内のテキストを増やしたら、もう一度
python tools/make_audio.py   # python tools/make_audio.py night（xmas）で、夜の森（クリスマス村）の音だけ
```

### Unity で開く・ビルドする

- Unity Hub で `unity/` フォルダを開き、`Assets/Scenes/Forest.unity` を再生します。
  メニュー **Shakutori > Setup Project** でマテリアル・シーンを作り直せます。
- ローカルでビルドして `docs/` を更新：`powershell -ExecutionPolicy Bypass -File tools/build_webgl.ps1`
  （`-Assets` でモデル・音などの生成から、`-Setup` で Unity のセットアップからやり直す）
- タイトルのデモ映像（`unity/Assets/StreamingAssets/Demo/エリア.mp4`）は、PlayMode のテスト `DemoRecorder` で作ります（指定したときだけ動く［Explicit］）：
  `Unity.exe -batchmode -projectPath unity -runTests -testPlatform PlayMode -testFilter Shakutori.Tests.DemoRecorder`
  （`SHAKU_DEMO_STILLS=1` で場面ごとの絵だけ、`SHAKU_DEMO_AREAS=forest,park` でエリアをしぼる）

### テスト

```powershell
powershell -ExecutionPolicy Bypass -File tools/run_tests.ps1            # すべて
powershell -ExecutionPolicy Bypass -File tools/run_tests.ps1 -Only PlayMode
```

| 種類 | 件数 | 場所 |
| --- | ---: | --- |
| Unity EditMode（単体） | 471 | `unity/Assets/Tests/EditMode` |
| Unity PlayMode（総合） | 280（網の目に歩く 16 件とデモ映像の 1 件は、指定したときだけ） | `unity/Assets/Tests/PlayMode` |
| Blender（単体） | 97 | `blender/tests` |
| Python（単体） | 27 | `tools/tests` |

テストの中身は [TESTING.md](TESTING.md) へ。

### 公開（CI/CD）

`main` に push すると `.github/workflows/deploy-pages.yml` が動き、GitHub Pages に公開されます。

1. リポジトリ設定 **Settings → Pages → Build and deployment → Source** を **GitHub Actions** にする（初回のみ）
2. そのままでも、リポジトリに入っているビルド済みの `docs/` が公開されます
3. GitHub Actions 上で Unity からビルドしたい場合は、**Settings → Secrets and variables → Actions** に次を登録します
   - `UNITY_LICENSE` … Unity Hub でライセンスを有効化したときにできる `Unity_lic.ulf` の中身（Windows: `C:\ProgramData\Unity\Unity_lic.ulf`）
   - `UNITY_EMAIL` / `UNITY_PASSWORD` … Unity アカウント（Pro ライセンスの場合は `UNITY_SERIAL` も）

   登録すると、push のたびに [game-ci/unity-builder](https://game.ci/) で WebGL をビルドして公開します。
4. ワークフローの権限は、ふだんは読むだけ（`contents: read`）。公開のジョブだけが `pages: write` / `id-token: write`、Unity のテストのジョブだけが `checks: write` を持ちます。

## くわしい説明（別のページ）

| ページ | 中身 |
| --- | --- |
| [GUIDE.md](GUIDE.md) | あそびのくわしい説明：うごきかた・きせかえ・なかよし・エリアのようす・名所・いきもののしぐさ |
| [TECH_NOTES.md](TECH_NOTES.md) | しくみ：しゃくとりむしの曲がり方・シェーダー・エリアの組み立て・いきもの・軽さのくふう・WebGL |
| [TESTING.md](TESTING.md) | テストの中身 |
| [IMPROVEMENTS.md](IMPROVEMENTS.md) | 遊んで気になった点を直した 100 の改善 |
| [MOVEMENT_IMPROVEMENTS.md](MOVEMENT_IMPROVEMENTS.md) | しゃくとりむしといきものの移動の改善 500 |
| [PHYSICS_IMPROVEMENTS.md](PHYSICS_IMPROVEMENTS.md) | 物理計算の改善 200 |
| [AREA_IMPROVEMENTS.md](AREA_IMPROVEMENTS.md) | 森・川辺・公園のエリアの改善 300 |
| [AREA_FIXES.md](AREA_FIXES.md) | 形や物の置き方の違和感の直し 300 と、物のモデル・見た目の直し |
| [MOUNTAIN_FIXES.md](MOUNTAIN_FIXES.md) | 山の遊びやすさの直し 100 |
| [CREATURE_FIXES.md](CREATURE_FIXES.md) | いきものの居場所の見なおし |
| [CREATURE_MOTIONS.md](CREATURE_MOTIONS.md) | いきものの動きの改善 300（しぐさ・脚・体のゆれ） |

## クレジット

- フォント: Noto Sans JP（SIL Open Font License 1.1）をサブセット化して使用 — `unity/Assets/UI/Fonts/LICENSE-NotoSansJP.txt`
- モデル・テクスチャ・音楽・効果音: すべてこのリポジトリのスクリプトで生成
