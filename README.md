# AssetScanner

[Click to Download](https://github.com/rieep3030/AssetScanner-Localize/releases/latest/download/AssetScanner-win-Setup.exe)

---

AssetScanner は、Unity／VRChat 向けのパッケージ、スクリプト、DLL を静的に解析するデスクトップアプリです。ファイルやフォルダーをウィンドウにドロップすると、リスクの評価と検出理由が表示されます。脅威データベースをダウンロードしておけば、オフラインでも既知の脅威と照合できます。

![AssetScanner のスキャン結果画面](Screenshot.png)

## 主な機能

- **ドラッグ＆ドロップ**で、`.unitypackage`、`.zip`、`.7z`、`.rar`、フォルダー、`.cs`、`.dll`、`.exe` をスキャンできます。
- **静的解析**では、対象のコードを実行せず、すべての解析を端末内で行います。
- **脅威情報との照合**では、SHA-256 ハッシュ、URL、IP アドレスを、ダウンロード済みの MalwareBazaar、URLhaus、Feodo Tracker のデータと照合します。
- **パッケージの展開**では、ZIP 形式と旧形式（gzip + tar）の `.unitypackage` に加え、通常の ZIP、7z、RAR アーカイブにも対応しています。中に入っている圧縮ファイルも 5 階層まで開いて調べ、開けないものは警告します。
- **C# スクリプトの解析**では、注意が必要な API（`Process.Start`、`Assembly.Load`、`DllImport`、`Reflection.Emit` など）の使用箇所、難読化の特徴、不審な URL や IP アドレスを検出します。
- **DLL／EXE の解析**では、独自の軽量な PE パーサーでインポート情報、セクション、エントロピーを調べます。
- **許可リスト**では、Poiyomi Toon、VRCFury、PumkinsAvatarTools、GoGoLoco の登録済みファイルを SHA-256 ハッシュで識別します。内容が変わったスクリプトは解析の対象になります。
- **ファイルの内訳**を確認するには、スキャン後に点数が表示されたカードをクリックします。ファイルが種類別に並び、個別の検出内容を確認できます。

## 対応形式

| 形式 | 解析内容・対応範囲 |
|---|---|
| `.unitypackage` | ZIP 形式と旧形式（gzip + tar） |
| `.zip` | 通常の ZIP アーカイブと Unity パッケージ構造の ZIP |
| `.7z`／`.rar` | 7z と RAR アーカイブ |
| フォルダー | サブフォルダーを含めて再帰的にスキャン |
| `.cs` | 個別の C# スクリプトを解析 |
| `.dll` | DLL の PE 構造を解析 |
| `.exe` | PE のインポート情報、エントロピー、文字列を解析 |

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

## 自動ビルドとリリース（CI/CD）

`master` に変更をプッシュすると、GitHub Actions が次の 3 環境向けにビルドし、GitHub の最新リリースを自動更新します。Markdown や指定の画像ファイルだけを変更した場合は対象外です。

| 対応環境 | 配布ファイル |
|---|---|
| Windows x64 | `AssetScanner-win-x64.zip` |
| Linux x64 | `AssetScanner-linux-x64.zip` |
| macOS x64 | `AssetScanner-osx-x64.zip` |

配布版は **.NET ランタイムを含む単一の実行ファイル**です。.NET ランタイムを別途インストールする必要はありません。

バージョンタグ（`v*`）をプッシュすると、上記の 3 環境に **macOS ARM64** を加えたリリースが作成されます。

## プロジェクト構成

```
AssetScanner/
  Config/             スキャナーの定数、許可リストのデータと照合処理
  Ingestion/          Unity パッケージや ZIP の展開、フォルダーの読み込み
  Analysis/
    Scripts/          C# スクリプトの解析と難読化の検出
    Dll/              独自の PE パーサーと DLL の解析処理
  Models/             主要な列挙型とデータモデル（Finding、FileRecord など）
  Pipeline/           ScanPipeline によるスキャン全体の制御
  Reporting/          ScanReport の生成
  Scoring/            リスクスコアの計算
  ThreatIntel/        オフライン用の脅威データベースの取得と検索
  Utils/              コンパイル済みの正規表現パターン

AssetScanner.Desktop/
  ViewModels/         Avalonia の MVVM パターンにおけるビューとデータの仲介
  Converters/         重要度やリスクの色分け、表示文言の日本語化
  MainWindow.axaml    メイン画面のレイアウト
```

## 脅威情報

画面上部の **「脅威データベースを更新」** をクリックすると、次の公開データをダウンロードして端末内に保存します。スキャン対象のファイルはアップロードされません。

- **MalwareBazaar** は既知のマルウェアの SHA-256 ハッシュを提供します。
- **URLhaus** は悪意のある URL とドメインを提供します。
- **Feodo Tracker** はマルウェアに指令を送るサーバー（C2 サーバー）の IP アドレスのブロックリストを提供します。

## 許可リストの仕組み

スクリプトを信頼済みと判定するには、登録されたパスに該当し、**SHA-256 ハッシュが完全に一致する**必要があります。ファイル名を変更しただけでは、この条件を満たせません。

パスが一致してもハッシュが異なる場合は、変更あり（`Modified`）として扱います。通常のスクリプト解析と難読化の検査を行い、検出結果に許可リストのファイルが変更されていることを示す補足を付けます。

安全性を確認済みのパッケージを許可リストに追加する手順は次のとおりです。

1. 画面上部の **「許可リスト用ハッシュを計算」** をクリックします。
2. 対象のパッケージファイルを選択します。
3. デスクトップに保存された `Whitelist_パッケージ名_日時.cs` を開き、生成された C# コードを `AssetScanner/Config/WhitelistData.cs` に貼り付けます。

## 外部データとクレジット

### 許可リストに登録済みのパッケージ

組み込みの許可リストには、次の Unity／VRChat 向けパッケージの SHA-256 ハッシュが含まれています。

| パッケージ | 作者 | 配布元・概要 |
|---|---|---|
| **Poiyomi Toon** | poiyomi | Unity 向けのトゥーンシェーダーパッケージ |
| **VRCFury** | VRCFury | [github.com/VRCFury/VRCFury](https://github.com/VRCFury/VRCFury) |
| **PumkinsAvatarTools** | rurre | [github.com/rurre/PumkinsAvatarTools](https://github.com/rurre/PumkinsAvatarTools) |
| **GoGoLoco** | Spokeek | [github.com/Spokeek/goloco](https://github.com/Spokeek/goloco) |

### 脅威情報の提供元

オフラインでの照合には、次の無料で利用できる公開データを使用します。

| データ名 | 提供元 | URL |
|---|---|---|
| **MalwareBazaar** | abuse.ch | [bazaar.abuse.ch](https://bazaar.abuse.ch) |
| **URLhaus** | abuse.ch | [urlhaus.abuse.ch](https://urlhaus.abuse.ch) |
| **Feodo Tracker** | abuse.ch | [feodotracker.abuse.ch](https://feodotracker.abuse.ch) |

### フレームワークとライブラリ

- **[Avalonia UI](https://avaloniaui.net/)** は、デスクトップアプリで使用するクロスプラットフォーム対応の .NET UI フレームワークです。
- **.NET 8** を対象ランタイムおよび開発用 SDK として使用しています。

## ライセンス

[MIT ライセンス](LICENSE.txt)
