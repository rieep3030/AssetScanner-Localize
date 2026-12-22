# AssetScanner

[Click to Download](https://github.com/rieep3030/AssetScanner-Localize/releases/latest/download/AssetScanner-win-Setup.exe)

---

AssetScanner は、Unity／VRChat 向けのパッケージ、スクリプト、DLL を静的に解析するデスクトップアプリです。ファイルやフォルダーをウィンドウにドロップすると、リスクの評価と検出理由が表示されます。

[Dean2k/AssetScanner](https://github.com/Dean2k/AssetScanner) を元にした日本語版（fork）です。画面の日本語化に加え、検出機能の追加や不具合の修正を行っています。

![AssetScanner のスキャン結果画面](Screenshot.png)

## 主な機能

- **ドラッグ＆ドロップ**で、`.unitypackage`、`.zip`、`.7z`、`.rar`、`.tar.gz`、フォルダー、`.cs`、`.dll`、`.exe` をスキャンできます。
- **静的解析**では、対象のコードを実行せず、すべての解析を端末内で行います。
- **パッケージの展開**では、中に入っている圧縮ファイルも 5 階層まで開いて調べます。
- **C# スクリプトの解析**では、プログラムの起動、ファイルの書き込み、通信など、注意が必要な処理（`Process.Start`、`Assembly.Load`、`DllImport`、`Reflection.Emit` など）の使用箇所、難読化の特徴、不審な URL や IP アドレスを検出します。
- **DLL／EXE の解析**では、インポート情報、セクション、エントロピー、文字列を調べます。.NET の DLL は、呼び出している機能も C# と同じ項目で調べます。
- **偽装の検出**では、拡張子を変えた実行ファイルや、`.lnk`、`.com` など Windows で直接実行できるファイルを検出します。
- **確認できないファイルの警告**では、パスワード付き、破損、サイズの上限超過（展開後 4 GB）などで調べられなかったものを知らせます。
- **許可リスト**では、Poiyomi Toon、VRCFury、PumkinsAvatarTools、GoGoLoco の登録済みファイルを SHA-256 ハッシュで識別します。内容が変わったスクリプトは解析の対象になります。
- **ファイルの内訳**を確認するには、スキャン後に点数が表示されたカードをクリックします。ファイルが種類別に並び、個別の検出内容を確認できます。

## インストールと更新

Windows（64 ビット）では、[AssetScanner-win-Setup.exe](https://github.com/rieep3030/AssetScanner-Localize/releases/latest/download/AssetScanner-win-Setup.exe) を実行してください。管理者権限は不要です。

- 新しいバージョンがあると、アプリに案内が表示されます。「更新して再起動」を押すと更新できます。
- インストールせずに使う場合は、[リリースページ](https://github.com/rieep3030/AssetScanner-Localize/releases/latest)の `AssetScanner-win-Portable.zip` を展開してください。右クリックメニューと自動起動は、設定画面でオンにすると使えます。
- アンインストールは、Windows の設定の「インストールされているアプリ」から行います。

Linux と macOS 向けの配布ファイルはありません。[ソースからビルド](#ビルドと起動)してください。

## 使い方

1. スキャンするファイルまたはフォルダーを、ウィンドウにドロップします。「ファイルを選択」や、エクスプローラーの右クリックメニュー「AssetScanner でスキャン」からも始められます。Windows 11 では「その他のオプションを表示」の中にあります。
2. リスクの段階、点数、検出理由を確認します。
3. 点数が表示されたカードをクリックすると、ファイルごとの内訳を確認できます。

### 点数の目安

| 表示 | 点数 |
|---|---|
| 検出なし | 0～30 点 |
| 低 | 31～75 点 |
| 中 | 76～100 点 |
| 高 | 101～150 点 |
| 重大 | 151 点以上 |

プログラムの起動など、重大な項目が 1 件あれば点数にかかわらず「高」以上、2 件以上あれば「重大」になります。

> **結果の見方**
> 点数は注意が必要な処理の多さを示すもので、悪意の有無を判定するものではありません。正規のツールでも点数が高くなることがあります。また、暗号化や特殊な書き方で隠された処理は検出できないことがあり、「検出なし」でも安全を保証するものではありません。

### 設定

右上の設定ボタンから、次の項目を変更できます。

- テーマ（システムと同じ、ライト、ダーク）
- コンピューターの起動時に自動で起動するか（Windows）
- ウィンドウを閉じたとき、システムトレイに残すか（Windows）
- 右クリックメニューに表示するか（Windows）
- アプリの更新を自動で確認するか

## 対応形式

| 形式 | 解析内容・対応範囲 |
|---|---|
| `.unitypackage` | ZIP 形式と旧形式（gzip + tar） |
| `.zip` | 通常の ZIP アーカイブと Unity パッケージ構造の ZIP |
| `.7z`／`.rar`／`.tar.gz` | 各形式のアーカイブ |
| フォルダー | サブフォルダーを含めて再帰的にスキャン |
| `.cs` | 個別の C# スクリプトを解析 |
| `.dll`／`.exe` | PE 構造、インポート情報、文字列を解析。.NET の場合は呼び出している機能も解析 |

## ビルドと起動

ソースからビルドするには、[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) が必要です。リポジトリのルートで次のコマンドを実行します。

```bash
dotnet build AssetScanner.sln
```

デスクトップアプリを起動します。

```bash
dotnet run --project AssetScanner.Desktop
```

実行ファイルを直接起動する場合は、先に `dotnet build AssetScanner.sln -c Release` でリリース版をビルドしてください。

**Windows**

```bash
AssetScanner.Desktop/bin/Release/net8.0/AssetScanner.Desktop.exe
```

**Linux／macOS**

```bash
AssetScanner.Desktop/bin/Release/net8.0/AssetScanner.Desktop
```

> **Windows でドラッグ＆ドロップできない場合**
> 管理者権限で起動した Visual Studio から実行するなど、アプリが管理者権限で動作している場合、Windows はエクスプローラーからのドロップをブロックします。エクスプローラーから通常の権限で `.exe` を起動するか、アプリの「ファイルを選択」を使ってください。

## プロジェクト構成

```
AssetScanner/
  Config/             スキャナーの定数、許可リストのデータと照合処理
  Ingestion/          Unity パッケージや圧縮ファイルの展開、フォルダーの読み込み
  Analysis/
    Scripts/          C# スクリプトの解析と難読化の検出
    Dll/              独自の PE パーサー、DLL と .NET の解析処理
  Models/             主要な列挙型とデータモデル（Finding、FileRecord など）
  Pipeline/           ScanPipeline によるスキャン全体の制御
  Reporting/          ScanReport の生成
  Scoring/            リスクスコアの計算
  Utils/              コンパイル済みの正規表現パターン

AssetScanner.Desktop/
  Assets/             アイコン、フォント
  Converters/         重要度やリスクの色分け、表示文言の日本語化
  Services/           設定の保存、自動更新、右クリックメニュー、トレイ、多重起動の制御
  Themes/             ライトとダークの配色
  ViewModels/         Avalonia の MVVM パターンにおけるビューとデータの仲介
  MainWindow.axaml    メイン画面のレイアウト
  SettingsView.axaml  設定画面のレイアウト
```

## 許可リストの仕組み

スクリプトを信頼済みと判定するには、登録されたパスに該当し、**SHA-256 ハッシュが完全に一致する**必要があります。ファイル名を変更しただけでは、この条件を満たせません。

パスが一致してもハッシュが異なる場合は、変更あり（`Modified`）として扱います。通常のスクリプト解析と難読化の検査を行い、検出結果に許可リストのファイルが変更されていることを示す補足を付けます。

安全性を確認済みのパッケージを許可リストに追加する手順は次のとおりです。

1. 画面上部の **「許可リスト用ハッシュを計算」** をクリックします。
2. 対象のパッケージファイルを選択します。
3. デスクトップに保存された `Whitelist_パッケージ名_日時.cs` を開き、生成された C# コードを `AssetScanner/Config/WhitelistData.cs` に貼り付けます。

## 外部データとクレジット

### 元のプロジェクト

[Dean2k/AssetScanner](https://github.com/Dean2k/AssetScanner)（MIT ライセンス）

### 許可リストに登録済みのパッケージ

組み込みの許可リストには、次の Unity／VRChat 向けパッケージの SHA-256 ハッシュが含まれています。

| パッケージ | 作者 | 配布元・概要 |
|---|---|---|
| **Poiyomi Toon** | poiyomi | Unity 向けのトゥーンシェーダーパッケージ |
| **VRCFury** | VRCFury | [github.com/VRCFury/VRCFury](https://github.com/VRCFury/VRCFury) |
| **PumkinsAvatarTools** | rurre | [github.com/rurre/PumkinsAvatarTools](https://github.com/rurre/PumkinsAvatarTools) |
| **GoGoLoco** | Spokeek | [github.com/Spokeek/goloco](https://github.com/Spokeek/goloco) |

### 使用しているソフトウェアと素材

| 名称 | 用途 | ライセンス |
|---|---|---|
| [.NET 8](https://dotnet.microsoft.com/) | 実行環境 | MIT |
| [Avalonia UI](https://avaloniaui.net/) | 画面 | MIT |
| [SkiaSharp／HarfBuzzSharp](https://github.com/mono/SkiaSharp) | 描画と文字の表示 | MIT |
| [SharpCompress](https://github.com/adamhathcock/sharpcompress) | `.7z` と `.rar` の展開 | MIT |
| [Velopack](https://velopack.io/) | インストールと自動更新 | MIT |
| [Noto Sans JP](https://fonts.google.com/noto/specimen/Noto+Sans+JP)、[Inter](https://rsms.me/inter/) | フォント | SIL Open Font License 1.1 |
| [Material Symbols](https://fonts.google.com/icons) | 設定画面などのアイコン | Apache License 2.0 |

著作権表示とライセンスの全文は [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) にあります。アプリの設定画面の「ライセンス情報」からも開けます。

## ライセンス

[MIT ライセンス](LICENSE.txt)
