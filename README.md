# precure-datastars-wintools

プリキュアデータベース「precure-datastars」向け Windows 用 ETL・データ管理ツール群。

プリキュアシリーズのエピソード情報（サブタイトル・放送日時・ナンバリング・パート構成・尺情報・YouTube 予告 URL 等）と、音楽・映像カタログ情報（CD / BD / DVD・商品・ディスク・トラック・歌・劇伴）、クレジット情報（OP / ED の階層構造、人物・企業・キャラクター・プリキュアの各マスタ）を MySQL データベースで管理するためのアプリケーション集です。Web 公開用の静的サイトジェネレータ `PrecureDataStars.SiteBuilder` により、ローカル MySQL の内容を静的 HTML として書き出せます。

> **現行バージョン: v1.5.13**。全バージョンの変更履歴は [`CHANGELOG.md`](CHANGELOG.md) を参照。

---

## ソリューション構成

```
precure-datastars-wintools.sln
│
├── PrecureDataStars.Data … データアクセス層（共通ライブラリ）
├── PrecureDataStars.Data.TitleCharStatsJson … 文字統計ビルダー（共通ライブラリ）
├── PrecureDataStars.Catalog.Common … カタログ GUI 共通（Dialog/Service/CSV Import）
├── PrecureDataStars.TemplateRendering … 役職テンプレ DSL 展開エンジン（共通ライブラリ）
├── PrecureDataStars.AmazonPaApi … Amazon Creators API クライアントライブラリ
├── PrecureDataStars.AudioFingerprint … 音の特徴量（ランドマーク指紋）の計算ライブラリ
│
├── PrecureDataStars.Episodes … エピソード管理 GUI（WinForms）
├── PrecureDataStars.Catalog … カタログ管理 GUI（WinForms）
├── PrecureDataStars.AmazonSync … Creators API 画像一括取得・書籍取り込み（コンソール）
├── PrecureDataStars.TitleCharStatsRefresh … サブタイトル文字統計の作り直し（内部用コンソール）
├── PrecureDataStars.ArtTrackRefresh … 配信音源（YouTube アートトラック）の定期の再確認（内部用コンソール）
├── PrecureDataStars.ArtTrackDetect … 配信音源（YouTube アートトラック）を発売後に探す（内部用コンソール）
├── PrecureDataStars.DeezerIsrcSync … 配信版の ISRC の取り込み（内部用コンソール）
├── PrecureDataStars.EpisodeLinkSync … 放送後のあらすじ・ラインナップ・予告のリンクの自動取り込み（内部用コンソール）
│
├── PrecureDataStars.BDAnalyzer … Blu-ray/DVD チャプター解析（WinForms）＋DB 連携
├── PrecureDataStars.CDAnalyzer … CD-DA トラック解析・音の特徴の記録（WinForms）＋DB 連携
│
├── PrecureDataStars.SiteBuilder … Web 公開用静的サイト生成（コンソール）
│
├── Directory.Build.props … 全プロジェクト共通の Version・LangVersion
└── db/
    ├── schema.sql … MySQL スキーマ定義（DDL、新規構築用）
    ├── migrations/ … バージョン別差分 SQL（スキーマ変更・マスタ変更のみ、バージョン昇順に適用）
    └── health_check/
        ├── master_consistency_check.sql … マスタ整合性の一括診断（SELECT のみ）
        └── role_label_text_list.sql … クレジットの役職の表記（画面の表記・役職名の誤記・1 行にまとめた役職の区切り）の一覧（SELECT のみ）
```

### プロジェクト詳細

| プロジェクト | 種別 | 概要 |
|---|---|---|
| **PrecureDataStars.Data** | クラスライブラリ | Model（Episode, Series, Product, Disc, Track, Song, SongRecording, BgmCue, BgmSession, VideoChapter 等）・Dapper ベースの Repository・DB 接続ファクトリを提供。全アプリケーションから参照される共通データ層。 |
| **PrecureDataStars.Data.TitleCharStatsJson** | クラスライブラリ | サブタイトル文字列を NFKC 正規化し、書記素単位でカテゴリ分類した統計 JSON を生成する `TitleCharStatsBuilder`。 |
| **PrecureDataStars.Catalog.Common** | クラスライブラリ | CDAnalyzer / BDAnalyzer / Catalog GUI で共有するダイアログ（`DiscMatchDialog`・`NewProductDialog`・`ConfirmAttachDialog`）、`DiscRegistrationService`（ディスク照合 → 登録ビジネスロジック）、歌・劇伴の CSV 取り込みサービス（`SongCsvImportService` / `BgmCueCsvImportService`）、最小 CSV リーダー（`SimpleCsvReader`、UTF-8/カンマ区切り、外部依存なし）を提供。 |
| **PrecureDataStars.AudioFingerprint** | クラスライブラリ | 音の特徴量（ランドマーク指紋）を取る `LandmarkFingerprinter`（WinForms・DB に依存しない純粋な計算）。16 ビット LE の PCM を受けてモノ化 → 11,025 Hz に間引き（窓付き sinc の FIR ローパス）→ 512 点 FFT（ホップ 256 ≒ 23 ms、Hann 窓）のスペクトログラム → 時間・周波数の局所的なピーク（1 秒あたり上限 24）→ 近くの時刻のピークとの対（1 ピークから 3 つまで、時刻差 2〜63 フレーム、周波数差 ±31 ビン）を「ビン 1（8 ビット）・ビンの差（6 ビット）・時刻の差（6 ビット）」の 20 ビットのハッシュにして、出現したフレーム番号と組にする。1 項目 6 バイト（ハッシュ 3 バイト LE ＋ フレーム 3 バイト LE）の時刻順のバイト列（`LandmarkFingerprint.ToBytes` / `ParseEntries`）。あわせて PCM 全体の SHA-256 を返す。取り方の版は `LandmarkFingerprinter.MethodVersion`（定数を変えたら上げる）。CDAnalyzer が使う。 |
| **PrecureDataStars.TemplateRendering** | クラスライブラリ | 役職テンプレ DSL の展開エンジン。Catalog 側プレビュー（`CreditPreviewRenderer`）と SiteBuilder 側 HTML 生成（`CreditTreeRenderer`）の双方から参照される。`TemplateContext` / `TemplateNode` / `TemplateParser` / `RoleTemplateRenderer` / `Handlers/ThemeSongsHandler` と、`LookupCache` 抽象化のための `ILookupCache` インターフェースを保持。`net9.0`（Forms 非依存）構成。 |
| **PrecureDataStars.AmazonPaApi** | クラスライブラリ | Amazon Creators API のクライアントライブラリ。OAuth 2.0 トークン管理（v2.x Cognito / v3.x Login with Amazon の自動切替・キャッシュ）・GetItems・SearchItems・App.config からの Credential ID / Secret / Version 読み出しヘルパを提供。Catalog（商品検索ダイアログと一括画像取得）と AmazonSync コンソールから ProjectReference 経由で参照される。 |
| **PrecureDataStars.Episodes** | WinForms GUI | シリーズ・エピソードの CRUD、MeCab によるかな/ルビ自動生成、パート構成の DnD 編集、URL 自動提案、文字統計表示、偏差値ランキング。 |
| **PrecureDataStars.Catalog** | WinForms GUI | 音楽・映像カタログ管理。閲覧専用の「ディスク・トラック閲覧」（翻訳値で一覧表示、ディスク総尺・トラック尺は M:SS.fff 表示、トラック単位で作詞／作曲／編曲を独立表示、劇伴は M 番号・メニュー表記の注釈付き）と、6 つの編集フォーム（商品・ディスク／トラック・歌・劇伴・マスタ類・クレジット系マスタ）をメニューから切り替える。クレジット系マスタは 15 タブ構成の `CreditMastersEditorForm`（プリキュア／人物／人物名義／企業／企業屋号／ロゴ／キャラクター／キャラクター名義／キャラクター続柄／家族関係／役職／役職テンプレート／エピソード主題歌／シリーズ種別／パート種別）。声優キャスティングは `credit_block_entries` の `CHARACTER_VOICE` エントリに一元化。`MusicCreditsMigrationForm` は未マッチング名義一覧 → 人物・名義登録 → 全シリーズ全列での構造化テーブル INSERT までをワンストップで実行（`SongCreditsRepository` / `SongRecordingSingersRepository` / `BgmCueCreditsRepository` を経由）。人物・キャラクターの編集タブには誕生日入力欄（生年 NumericUpDown ＋「不明」チェック／公開可否コンボ／月・日コンボ）、人物タブには没年月日入力欄（没年 NumericUpDown ＋「なし」チェック／月・日コンボ）。かな・英語表記は `KanaRomanizer`（パスポート式、長音符無音・撥音 n・促音は子音重ね）で自動補完候補を提示。 |
| **PrecureDataStars.BDAnalyzer** | WinForms GUI | Blu-ray (.mpls) / DVD (.IFO) のチャプター情報を解析し、各章の尺・累積時間・秒数（四捨五入）を表示。ディスク挿入の自動検知対応。DVD は `VIDEO_TS.IFO` 指定でフォルダ全走査モード（多話収録 DVD 対応）。Blu-ray も `BDMV/PLAYLIST` 配下指定時はフォルダ全走査モード。DB 連携パネルで既存ディスクとの照合・新規商品登録が可能。Blu-ray はチェックしたチャプターを 1 本ずつ m2ts に切り出せる（ファイルサイズ・ビットレートの計測用）。 |
| **PrecureDataStars.CDAnalyzer** | WinForms GUI | CD-DA ディスクの TOC・MCN・ISRC・CD-Text を SCSI MMC コマンドで直接読み取り。DB 連携パネルで TOC（総尺と全トラックの開始 LBA）の完全一致でディスク照合し、既存反映 or 新規商品＋ディスク登録までを 1 画面で実行。品番の決まった盤は「音の特徴を記録」で全トラックの音を READ CD で読み、トラックごとの指紋（`PrecureDataStars.AudioFingerprint`）と PCM の SHA-256 を `track_audio_fingerprints` に入れる。メディア挿入時に MMC `GET CONFIGURATION` で Current Profile を確認し、CD 系プロファイル以外（DVD / BD / HD DVD）はハンドルを即クローズ。 |
| **PrecureDataStars.SiteBuilder** | コンソール | Web 公開用の静的サイト生成ツール。ローカル MySQL の内容を読み出し、シリーズ・エピソードを中心とした静的 HTML 一式を `out/site/` に書き出す。テンプレートエンジンは Scriban、共通レイアウト＋コンテンツの 2 段レンダリング。エピソード詳細・人物／企業／プリキュア／キャラクター詳細・クリエイター・楽曲・劇伴・商品・統計の各ページ群を生成する。`CreditInvolvementIndex` 経由で「人物・企業・キャラごとにどのシリーズのどのエピソードに、どの役職で関与したか」を逆引きする。 |
| **PrecureDataStars.AmazonSync** | コンソール | `products` テーブルから ASIN を持つ商品を抽出し、Creators API GetItems で `cover_image_url` を一括更新するバッチ。鮮度切れ判定（取得から 20 時間経過 or 未取得）で対象を絞り込み（Amazon アソシエイトの Creators API 使用要件で、画像のリンクの保存は最長 24 時間。本番デプロイの `scripts/deploy.ps1` がビルドの前に `--target all` で流し、毎日の定時デプロイで全件を取り直す。Amazon が答えたうえで画像が無かった側は保存していた URL を空にし、通信・応答の失敗があったものは書き換えずに次の巡回で取り直す）、巡回では ASIN を 10 件ずつまとめて GetItems で引き（まとめた要求が失敗したときはその 10 件を 1 件ずつ引き直す）、Creators API レート制限（1 TPS）順守のため各リクエスト間に 1.1 秒スリープを挟む。Creators API への 1 要求（トークンの取得を含む）が時間切れ（20 秒）になったら、5 秒・15 秒の間を置いて 2 回まで問い合わせ直す。それでも時間切れなら、残りの ASIN は引かずに今の画像を残し、次の巡回で取り直す（終了コードは 0 のままで、デプロイは止まらない）。CLI オプションは `--all`（全件強制再取得）／`--asin B0XXXXXXXX`（単一テスト）／`--search "キーワード" --index Books`（検索の診断）／`--dry-run`（DB 更新せず表示のみ）／`--target products|books|all`（巡回対象の切替）。優先順位は CD ASIN → デジタル ASIN で、最初に画像 URL が取れた方を採用して `cover_image_source = amazon_cd` または `amazon_digital` で記録。書籍については表紙巡回（代表は紙優先）に加えて、`--import-book`（ASIN から書誌・書影・クレジットを組み立てて `books` へ登録）と `--attach-print --book-id N --print-asin X`（Kindle 版だけで登録済みの書籍へ紙版を合流）も担う。 |
| **PrecureDataStars.TitleCharStatsRefresh** | コンソール（内部用） | 指定したエピソードの `title_text` を Episodes の保存時と同じ `TitleCharStatsBuilder` にかけ、`title_char_stats` を作り直す。サブタイトルを DB 直接で直したあとに使う。引数だけなら DB の統計との違いを表示するのみで、`--apply` を付けたときだけ違いのある話を 1 トランザクションで書き換える（`title_char_stats` 以外の列には触れない）。配布 ZIP には含めない。使い方は「エピソード管理」を参照。 |
| **PrecureDataStars.ArtTrackRefresh** | コンソール（内部用） | 割り当て済みの配信音源（YouTube アートトラック）を YouTube Data API で確かめ直し、埋め込み可否・地域制限・公開時刻・確認時刻を更新する。消えた動画は割り当てを外し、変化のあった商品は取り込み状態を `AMBIGUOUS` に戻す。`scripts/deploy.ps1` が本番デプロイの最初に流す。配布 ZIP には含めない。使い方は「商品・ディスク管理画面」の「配信音源の取り込みと再確認」を参照。 |
| **PrecureDataStars.ArtTrackDetect** | コンソール（内部用） | 発売から 21〜90 日の、取り込み状態が空の商品（CD+DVD 盤・限定盤・配信されない種別や特典の盤は除く）の配信音源（YouTube アートトラック）を YouTube Data API の検索で探し、全トラックがそろって合った商品だけ動画 ID を書く。合わないものがあれば書かずに `AMBIGUOUS` にして知らせる。タスクスケジューラから `scripts/scheduled-art-track-detect.ps1` 経由で毎日 5:40 に動かす。配布 ZIP には含めない。使い方は「商品・ディスク管理画面」の「配信音源の取り込みと再確認」を参照。 |
| **PrecureDataStars.DeezerIsrcSync** | コンソール（内部用） | CD のトラックに、配信版の ISRC（`tracks.digital_isrc`）を Deezer の公開 API（認証なし）から取り込む。商品ごとに配信のアルバムを特定し（`products.deezer_album_id`）、「何枚目・何曲目」で突き合わせる。定時デプロイには組み込まず手で回す。配布 ZIP には含めない。使い方は「商品・ディスク管理画面」の「配信版の ISRC」を参照。 |
| **PrecureDataStars.EpisodeLinkSync** | コンソール（内部用） | TV の各話の、放送後に公式から出るリンク（東映アニメーションのあらすじ `episodes.toei_anim_summary_url`・作品ラインナップ `toei_anim_lineup_url`・公式 YouTube チャンネルの予告 `youtube_trailer_url`）を見つけ、空の列にだけ書く。放送済みで主題歌の紐付けが空の回には、前の話の OP・ED を写す。タスクスケジューラから `scripts/scheduled-episode-links.ps1` 経由で動かす（日曜 9:00 から見続ける回と、毎日 5:50 の 1 回）。配布 ZIP には含めない。 |

---

## 動作要件

- **OS**: Windows 10 以降（CDAnalyzer / BDAnalyzer はドライブ P/Invoke のため Windows 専用）
- **ランタイム**: .NET 9 SDK
- **データベース**: MySQL 8.0+
- **外部ライブラリ（NuGet）**:
  - Dapper / MySqlConnector（データアクセス）
  - MeCab.DotNet（形態素解析 — Episodes GUI のみ）
  - System.Configuration.ConfigurationManager

---

## セットアップ

### 1. データベース構築（新規）

```bash
mysql -u root -p < db/schema.sql
```

`db/schema.sql` でデータベース `precure_datastars` と全テーブルが作成される。

### 1'. 既存環境からのアップグレード

`db/migrations/` 配下の差分 SQL をファイル名のバージョン昇順に適用する。各スクリプトは `INFORMATION_SCHEMA` で対象オブジェクトの存在を確認してから DDL を実行する冪等設計のため、適用済みのバージョンを再実行しても安全に素通りする。差分 SQL のファイル名は `v<VERSION>_migration_<topic>.sql` 形式（`VERSION` は `Directory.Build.props` のリリースバージョン、`topic` は英小文字スネークケース）。データ補正を伴う UPDATE も未設定行のみを対象にするなど非破壊。新規構築では `db/schema.sql` が常に最新スキーマを表す。

`db/migrations/` に置くのはスキーマ変更（DDL）とマスタ変更（`roles` / `part_types` / `role_templates` 等の共通マスタ）に限る。特定の `song_id` / `episode_id` を名指しで直すような一回限りのデータ修正 SQL は、どの環境にも一般には適用できず再実行もされないため、リポジトリでは管理しない。

### 2. 接続文字列の設定

DB 接続が必要なプロジェクト（Episodes / Catalog / CDAnalyzer / BDAnalyzer / SiteBuilder / AmazonSync / TitleCharStatsRefresh / ArtTrackRefresh / ArtTrackDetect / DeezerIsrcSync / EpisodeLinkSync）の `App.config.sample` を `App.config` にコピーし、接続文字列を設定する。Catalog・ArtTrackRefresh・ArtTrackDetect は、配信音源を扱うための YouTube Data API v3 の API キー（`appSettings` の `YouTube.ApiKey`）も設定する。EpisodeLinkSync も、公式 YouTube チャンネルの予告を探すのに同じキーを設定する。

```xml
<connectionStrings>
  <add name="DatastarsMySql"
       connectionString="Server=localhost;Port=3306;Database=precure_datastars;Uid=YOUR_USER;Pwd=YOUR_PASSWORD;CharSet=utf8mb4;"
       providerName="MySqlConnector" />
</connectionStrings>
```

### 3. ビルド・実行

```bash
dotnet build precure-datastars-wintools.sln
dotnet run --project PrecureDataStars.Episodes
dotnet run --project PrecureDataStars.Catalog
```

### 4. リリースビルド（配布用 ZIP の作成）

`scripts/build-release.ps1` が配布対象の全 EXE プロジェクトを `publish` → ZIP 化し、`release/` フォルダに集約する。バージョン番号は `Directory.Build.props` から自動取得される。

**VSCode から**: `Ctrl+Shift+B` で既定タスク「Release Build」を起動。タスク一覧:

- **Release Build**：フレームワーク依存（配布先に .NET 9 Desktop Runtime が必要）
- **Release Build (Self-Contained)**：ランタイム同梱（配布先に .NET 不要・サイズ大）
- **Release Build (Skip Clean)**：前回の publish を再利用して差分のみ更新（動作確認用）
- **Release Clean**：`publish/` と `release/` を削除
- **dotnet build**：開発用の通常ビルド

**コマンドラインから**:

```powershell
.\scripts\build-release.ps1                # フレームワーク依存
.\scripts\build-release.ps1 -SelfContained # 自己完結
.\scripts\build-release.ps1 -SkipClean     # 差分ビルド
```

**生成される配布物** (`release/` 配下):

- `PrecureDataStars.Catalog-v<VERSION>-win-x64.zip`
- `PrecureDataStars.CDAnalyzer-v<VERSION>-win-x64.zip`
- `PrecureDataStars.BDAnalyzer-v<VERSION>-win-x64.zip`
- `PrecureDataStars.Episodes-v<VERSION>-win-x64.zip`
- `PrecureDataStars.SiteBuilder-v<VERSION>-win-x64.zip`
- `PrecureDataStars.AmazonSync-v<VERSION>-win-x64.zip`
- `precure-datastars-db-v<VERSION>.zip`（`schema.sql` + `migrations/*`）

`PrecureDataStars.AmazonPaApi` はクラスライブラリのため独立 ZIP は出力されず、`Catalog` と `AmazonSync` の publish 出力にそれぞれ DLL として同梱される。

完走後のコンソールに表示される「Next steps」に従って `git tag` → `git push --tags` → GitHub Releases へ `release/*.zip` をアップロードする。

### 5. データベースのバックアップと復元

`scripts/backup-db.ps1` が `precure_datastars` の mysqldump を取り、`scripts/restore-db.ps1` がそれを復元する。`scripts/register-backup-task.ps1` で毎日 1 回の自動実行をタスクスケジューラに登録する。保存先などの機械固有の値はリポジトリに置かず、`%APPDATA%\precure-datastars\` の設定ファイルで指定する。

**仕組み**

- `backup-db.ps1`：稼働中のまま整合性のとれたダンプ（`--single-transaction`）を取って gzip 圧縮し、`precure_datastars_YYYYMMDD-HHmm[_ラベル].sql.gz` の名前で保存先（`backup-settings.json` の `localDir`）に置き、同じものをミラー先（`mirrorDir`。別のドライブやクラウドの同期フォルダ）へ写す。ミラー先のドライブが無いときは警告だけ出し、写せなかった分は次回の実行で写す。ダンプの先頭にはダンプ時点の binlog の座標をコメントで記録し（`--source-data=2`）、同じ瞬間に binlog を切り替える（`--flush-logs`）。中身の大きいテーブル（`-DataExcludedTables`。既定は CD の音の特徴量 `track_audio_fingerprints`。元のディスクから取り直せる）は表の定義だけ取って中身は取らず、ダンプの末尾に `--no-data` のダンプとして足す。あわせて、リポジトリに入れていないローカル専用ファイル（`db/data-fixes/`、各プロジェクトの `App.config`、`CLAUDE.md`、`docs/*.md`、`.claude/settings.local.json`、Claude Code のメモリ）を `local-files_YYYYMMDD-HHmm_<内容ハッシュ>.zip` にまとめる。この ZIP はラベルなしの実行（毎日の自動実行など）でだけ作り、内容が前回と同じなら作らない。`db/data-fixes/` のうち、元の画像と最後に流した SQL から作り直せるもの（画像、作業フォルダ `*_work/` の中間ファイル、`__pycache__`・`.pyc`・`.bak`）は含めない。結果は保存先の `backup.log` に 1 行ずつ追記する。
- 世代の間引き：ファイル名の日時で判定し、保存先・ミラー先とも同じ規則で消す。直近 30 日（`-KeepAllDays`）は、無印のダンプはすべて、ローカル専用ファイルの ZIP は 1 日に 1 つ（その日で最も新しいもの）を残す。それより前は週に 1 つ（その週で最も古いもの）を 1 年（`-KeepWeeklyDays`）まで、さらに前は月に 1 つ（その月で最も古いもの）を無期限に残す。ラベル付き（手動）のダンプは 7 日（`-KeepLabeledDays`）で消す。それより前の時点には無印のダンプとサーバの binlog から戻せる。種類ごとの最新の 1 つは消さない。`-NoPrune` で間引きをしない。
- サーバの binlog（`log_bin=ON`、ROW 形式、30 日保持）と組み合わせると、ダンプ以後の任意の時点まで戻せる。binlog は DB と同じディスクにあるので、守れるのは操作ミスまでで、ディスク故障にはダンプのミラーで備える。
- `restore-db.ps1`：既定では検証用スキーマ `precure_datastars_restore_test` に復元し、本番とテーブルごとの行数と `CHECKSUM TABLE` を突き合わせて表にし（バックアップで中身を取っていないテーブルは「中身は対象外」として不一致に数えない）、終わったら検証用スキーマを消す（復元の訓練。仕組みを入れたときと月 1 回）。検証用の流し込みは binlog に残さない。`-ToProduction` で本番スキーマそのものを置き換える（直前に `-Label before-restore` の退避を取り、スキーマ名の入力で確認する）。接続は Catalog の `App.config` の root 接続文字列を読んで使う。

**初期設定（1 回だけ）**

1. バックアップ専用ユーザーを作る（root で実行。パスワードは任意の文字列に置き換える）：

```sql
CREATE USER 'backup_ro'@'localhost' IDENTIFIED BY '<パスワード>';
GRANT SELECT, SHOW VIEW, TRIGGER, EVENT, LOCK TABLES ON precure_datastars.* TO 'backup_ro'@'localhost';
GRANT RELOAD, REPLICATION CLIENT, SHOW_ROUTINE ON *.* TO 'backup_ro'@'localhost';
FLUSH PRIVILEGES;
```

   `RELOAD` は `--flush-logs`、`REPLICATION CLIENT` は binlog の座標の記録、`SHOW_ROUTINE` はストアドルーチンのダンプに要る。

2. 接続情報を `%APPDATA%\precure-datastars\backup.cnf` に置く（スクリプトにも引数にもパスワードを書かない）：

```ini
[client]
user=backup_ro
password=<パスワード>
host=localhost
port=3306
```

3. 保存先などを `%APPDATA%\precure-datastars\backup-settings.json` に置く（`mirrorDir` と `claudeMemoryDir` は無ければ省略。引数 `-LocalDir` などで上書きできる）：

```json
{
  "localDir": "<保存先のディレクトリ>",
  "mirrorDir": "<ミラー先のディレクトリ>",
  "claudeMemoryDir": "<Claude Code のメモリのディレクトリ>"
}
```

4. 毎日の自動実行を登録する（現在のユーザーの「ログオン中だけ実行」のタスク。管理者権限は要らない）：

```powershell
.\scripts\register-backup-task.ps1            # 毎日 04:00（PC が起きていなければ次に使えるとき）
.\scripts\register-backup-task.ps1 -At 03:30  # 時刻を変える
.\scripts\register-backup-task.ps1 -Unregister
```

**手動で取る**

DB へ書き込む作業（クレジットの投入・欠番詰め・マイグレーション・データ修正）の前に、印をつけて取る（ダンプだけ取り、ローカル専用ファイルの ZIP は作らない）：

```powershell
.\scripts\backup-db.ps1 -Label before-hs12
```

**復元**

```powershell
.\scripts\restore-db.ps1                                        # 最新のダンプを検証用スキーマに復元して本番と突き合わせる
.\scripts\restore-db.ps1 -DumpFile <path>.sql.gz                # ダンプを指定
.\scripts\restore-db.ps1 -DumpFile <path>.sql.gz -ToProduction  # 本番を置き換える
```

ダンプ以後の操作を足す（特定の時点への復元）には、ダンプの先頭のコメントに書かれた binlog のファイル名と位置から、戻したい時刻の直前までを `mysqlbinlog` で SQL に起こして流す。binlog は MySQL のデータディレクトリにあり、読むには管理者権限が要る。

```powershell
# 1. ダンプの先頭の "-- CHANGE REPLICATION SOURCE TO SOURCE_LOG_FILE='...', SOURCE_LOG_POS=...;" を見る
# 2. そのファイルから、戻したい時刻の直前までを SQL に起こす（以降のファイルがあれば続けて並べる）
& "C:\Program Files\MySQL\MySQL Server 8.0\bin\mysqlbinlog.exe" --database=precure_datastars `
    --start-position=<位置> --stop-datetime="2026-10-04 12:34:56" `
    --result-file=replay.sql "<データディレクトリ>\<ファイル名>"
# 3. 本番に流す
& "C:\Program Files\MySQL\MySQL Server 8.0\bin\mysql.exe" -u root -p precure_datastars -e "source replay.sql"
```

---

## 主要ワークフロー

### エピソード管理

`PrecureDataStars.Episodes` でシリーズとエピソードの CRUD、サブタイトルのかな・ルビ編集、パート構成（アバン・OP・A/B パート・ED・予告）の編集を行う。新規エピソード追加後はサブタイトル文字統計（`title_char_stats`）と YouTube 予告動画 URL・特別予告（本放送時）URL を必要に応じて補完する。

サブタイトル（`title_text`）を Episodes を通さずに DB で直したときは、`PrecureDataStars.TitleCharStatsRefresh` で文字統計を作り直す。話はシリーズのスラッグと話数（`--episode 2012tv:13`、カンマ区切りで複数可）か `--episode-id` で指定し、`--all` で全話を点検できる（`--all` では違いのある話だけを並べる）。引数だけなら違い（`categories.Punct: 3.0 → 3` のように JSON のパスごと）を表示するだけで、`--apply` を付けたときだけ書き込む。指定した話が 1 つでも見つからなければ何も書かずに止まる（終了コード 2）。

```bash
dotnet run --project PrecureDataStars.TitleCharStatsRefresh -- --episode 2012tv:13            # 表示のみ
dotnet run --project PrecureDataStars.TitleCharStatsRefresh -- --episode 2012tv:13 --apply    # 書き込み
dotnet run --project PrecureDataStars.TitleCharStatsRefresh -- --all                          # 全話の点検
```

エピソード編集画面の「雑誌サブタイトル掲載」行では、アニメ雑誌でのサブタイトル掲載状態（データなし / 掲載 / 非公開 / 未定）を選択する。横に放送日から自動解決した担当号（「→ 2026年9月号 (2026/8/7発売)」）が読み取り専用で表示され、データなしのときは「サイト非表示」、担当号が確定しない（号マスタの次号未登録）ときは赤字警告になる。「号マスタ...」ボタンで開くダイアログから、アニメ雑誌の号マスタ（年・月・発売日）を一覧編集できる（次号の発売予定日は先行登録する運用）。サブタイトルが未確定（空欄）のまま保存できるのは掲載状態が「非公開」または「未定」のときだけで、それ以外はエディタ・リポジトリ・DB CHECK の三層で弾かれる。

### 音楽カタログ登録

#### A. CD の登録

1. `PrecureDataStars.CDAnalyzer` を起動し、CD をドライブに挿入
2. 「読み取り」（または CD の挿入時の自動読み込み）で TOC・MCN・ISRC・CD-Text を取得。読み取りエラー・TOC が読めない・メディア未挿入の判定・ドライブの取り外しの通知による中断のときは、1 秒おきに最大 30 回まで読み直す（DVD / BD と分かったときは読み直さない。止めるのは「キャンセル」だけ）。挿入・取り外しの通知は、選んでいるドライブのボリュームのものだけを受ける（USB 機器などの通知では読み取りを止めない）。選んでいるドライブの通知ではドライブの一覧を作り直さない（画面の読み取り結果を消さない）。自動読み込みは 1 回の挿入につき 1 回で、盤を読み終えたら、本当に取り出されるまで挿入の通知では読み直さない（「読み取り」ボタンはいつでも読む）。こちらがドライブを読みに行ったことなどで、盤が入ったままでも取り外しと挿入の通知が届くため、取り外しの通知を受けたら GET CONFIGURATION で盤がまだ入っているかを確かめ、入っていれば何もしない（盤が無いか確かめられなかったときだけ、読み取りの中断・照合ダイアログを閉じる・画面を空にする）。さらに、直前に反映した盤と TOC・ISRC がまったく同じ盤を 5 秒以内にまた読んだときは、同じ盤の読み直しとみなして自動では反映しない。照合・登録や音の特徴の記録の途中に CD を入れたときは、終わってから読み込む
3. 読み取れたら続けて `DiscRegistrationService` を通じた照合（CDDB Disc ID で絞り込み → TOC 完全一致）が自動で走る。候補が 1 点に絞れたら、ダイアログを出さずにその既存ディスクへ物理情報を反映し（タイトル等の Catalog 情報は保全）、結果を DB 連携パネルのステータスに出す。候補が複数点でも、同じ発売日の別々の商品の版（初回盤と通常盤など）だけなら、次の決まりで 1 点に決めて同じく反映する（決め方もステータスに出す）: ①読んだ CD の MCN があれば、別の MCN をすでに持っている候補を除き、1 点に絞れたらそれに決める ②読んだ ISRC と DB の ISRC が食い違うトラックのある候補を除き（両方に ISRC があるトラックだけを比べる）、1 点に絞れたらそれに決める（カラオケの ISRC が版ごとに違う盤など） ③残りを品番の若い順に並べ、5 分以内に読まれていない（`last_read_at`）最初の 1 点に決める（版を続けて読むと若い方から順に埋まる）。同じ商品の中の候補・発売日の違う候補が混ざるとき、全部が 5 分以内に読まれているとき、候補が 0 点のときは `DiscMatchDialog` を開いて選ぶのを待つ（ウィンドウを前面に出して開く。待っている間に CD を抜くと閉じる）。照合中は読み取り・ドライブ変更は押せない。「既存ディスクと照合 / 新規登録...」ボタンを押すと、候補が 1 点でも必ず `DiscMatchDialog` を開く（やり直し用）。`DiscMatchDialog` のアクションは 3 通り:
   - **「選択したディスクに反映」**: TOC 一致した既存ディスクの物理情報のみ更新（タイトル等の Catalog 情報は保全）
   - **「選択したディスクの商品に追加」**: 既存の複数枚組商品に新しいディスクを追加するケース。`DiscMatchDialog` のグリッドで対象 BOX のいずれかのディスクを選択した状態で押下する。`ConfirmAttachDialog` で確認・シリーズ継承選択 → 品番候補入りの入力プロンプトで品番確定 → 新ディスクを INSERT。組内番号 (`disc_no_in_set`) は商品配下の全ディスクを品番順に自動再採番、`disc_count` も所属ディスク数 + 1 に自動更新される
   - **「新規商品＋ディスクとして登録」**: 商品もディスクも新規作成。品番入力 → `NewProductDialog` で商品種別・タイトル・シリーズ・発売日等を設定 → ディスク＋トラックを一括登録。`NewProductDialog` で選択したシリーズは Disc 側の `series_id` に適用される
4. **音の特徴の記録**: DB 連携パネルの「照合・登録のあと音の特徴も記録」をオンにしておくと、照合・登録（自動の反映も含む）で品番が決まったら続けて記録を始める（既定はオフ。オフなら自分からは始めない。あとから「音の特徴を記録」ボタンでも取れる。品番の決まった盤だけ押せる）。全オーディオトラック（データトラックは除く）の音を SCSI MMC の READ CD (0xBE) で 2352 バイト／セクタのまま 26 セクタずつ読み（転送量の上限で失敗したらセクタ数を半分にして読み直す）、トラックごとに `LandmarkFingerprinter` で指紋と PCM 全体の SHA-256 を取って `track_audio_fingerprints` に入れる（同じトラックの行は置き換える）。1 トラック終わるごとに DB へ入れるので、「中止」で止めてもそこまでは残る。実行中はステータスにトラックと進み具合（%）を出し、読み取り・ドライブ変更・DB 連携は押せない

> **非 CD メディア投入時の挙動**: DVD / Blu-ray / HD DVD 投入時は MMC `GET CONFIGURATION` の Current Profile 判定で読み取りをスキップしハンドルを即クローズする。自動検知経由はステータスラベル通知のみ、手動「読み取り」時はメディア種別を案内するダイアログを表示。GET CONFIGURATION 非対応の旧ドライブは安全側で従来の TOC 読み取りにフォールバック。
>
> **MCN / ISRC の取得仕様**: MCN（JAN/EAN バーコード）と ISRC は SCSI MMC の READ SUB-CHANNEL (0x42) で取得。ISRC は対象トラック内への SEEK(10) を挟んで読む。先頭へ SEEK した直後は直前のトラックの ISRC が残っていることがあるため、1 回目は先頭から 2 秒（短いトラックは長さの半分）入った位置で読む。ディスク内に 1 件でも取得できれば「収録盤」と判定し、未取得トラックだけトラックの真ん中で最大 5 回再試行する。1 件も無ければ未収録盤として再試行しない（ディスク単位ゲート）。さらに、前のトラックと同じ ISRC が読めたトラックは読み違いとみなし、その値を退けてトラックの真ん中で最大 5 回読み直す（別の値が取れなければ最初の値を残す）。取得値は `discs.mcn`（照合最優先キー）・`tracks.isrc` に格納。
>
> **公開サイトでの掲示**: MCN は商品基本情報テーブルに「JAN」行として 1 回表示（CD 含む商品のみ、先頭 CD ディスクの MCN を採用）。各トラックの ISRC は、トラック番号の丸にドット枠を付けて示し、ホバーで `title` ツールチップ、押す（タップ）と ISRC ポップアップ（HTML の popover、画面中央）を開く。ポップアップには ISRC、同じ ISRC を持つほかの収録、同じ音源で ISRC が違う収録（歌は録音・サイズ・パート、劇伴は M ナンバーが同じもの。1 トラックに中身が 2 つ以上あるトラックは比べない）を、発売日順に盤名・品番・トラック番号で並べ、各行はその盤のそのトラックへリンクする。トラック尺は整数部「m:ss」＋小数 2 桁を `.micro-fraction` 縮小表示。商品 JAN が 13 桁数字のとき商品 JSON-LD に schema.org `gtin13` を出力。
>
> **ジャケット画像と購入リンク**: 商品見出し直下にジャケット画像＋外部リンクを並べる。Amazon リンクは物理パッケージ向けの `amazon_asin_cd`（「Amazon で買う (CD)」）とデジタル音源向けの `amazon_asin_digital`（「Amazon で聴く (デジタル)」）の 2 系統を並列表示（v1.4.2 で Apple Music / Spotify 経路は撤去、Amazon Creators API 一本運用に整理）。画像は `products.cover_image_url` にキャッシュした URL を Amazon CDN へホットリンク（`loading=lazy decoding=async`）。`cover_image_source` は `amazon_cd` / `amazon_digital` の 2 値で、採用優先順位は CD ASIN → デジタル ASIN。取得は SiteBuilder ビルドから分離し、Catalog の「画像取得」ボタン（手動・差分）または `PrecureDataStars.AmazonSync` コンソール（バッチ・鮮度切れ自動判定）で行う。外部リンクはすべて `rel="nofollow sponsored noopener"` ＋ `target=_blank`、`AmazonAssociateTag` が設定されていれば `?tag=` 付与でアフィリエイト計測対象。JSON-LD では `offers` 配列に物理／デジタルそれぞれの Offer を出力。

#### B. BD/DVD の登録

1. `PrecureDataStars.BDAnalyzer` を起動。自動または手動で `.mpls` / `.IFO` をロード
   - **Blu-ray**: `BDMV/PLAYLIST/*.mpls` の任意 1 個を指定。親フォルダが `PLAYLIST` であることが検出されると、フォルダ内の全 `*.mpls` を走査して有意なタイトルを並列抽出するフォルダ全走査モードに切り替わる。ロゴ・著作権警告等の短尺ダミーと、anti-rip 系の重複プレイリストは自動除外（フィルタ仕様は後述）
   - **Blu-ray（単一プレイリストモード）**: `BDMV/PLAYLIST` 配下にない `.mpls` ファイルを直接指定すると、そのプレイリスト 1 個だけを解析
   - **DVD**: `VIDEO_TS/VIDEO_TS.IFO` を指定。下記の二段階ルーティングでチャプター一覧を抽出
   - **DVD（単一 VTS モード）**: `VTS_xx_0.IFO` を直接指定すると、その VTS の先頭 PGC のみを解析
2. 「既存ディスクと照合 / 新規登録...」で照合（チャプター数 + 総尺 ms ±1 秒による TOC 曖昧のみ）
3. 反映時は `discs` テーブルの物理情報が同期され、`video_chapters` テーブルへチャプター情報が一括登録される（再読み取り時は「全削除 → 置換」で上書き）
   - 自動投入されるのは `start_time_ms` / `duration_ms` / `playlist_file` / `source_kind` の物理情報のみ
   - `title` / `part_type` / `notes` は NULL のまま登録され、Catalog GUI 側で手動補完
   - フォルダ全走査モードでは `chapter_no` はディスク全体で通し番号、`playlist_file` にはタイトル識別子（DVD VMGI モードでは `Title_01` 等、Per-VTS モードでは `VTS_02` 等、Blu-ray は MPLS ファイル名）
   - `start_time_ms` はタイトル単位の相対時刻（各タイトルの先頭 = 0ms）
4. **Blu-ray の情報の記録（bd_*。品番の登録は要らない）**：`BDMV/PLAYLIST` 配下の MPLS を指定して読んだときは、あわせて BDMV の管理ファイル（`CERTIFICATE/id.bdmv`・`index.bdmv`・`MovieObject.bdmv`・`PLAYLIST/*.mpls`・`CLIPINF/*.clpi`・`META/DL/bdmt_*.xml`・`AUXDATA/sound.bdmv`。いずれも暗号化されていない）から読めるものを片っ端から読み（`BdmvStructureReader`）、ディスク ID を鍵にした `bd_*` テーブル群（下記「Blu-ray の情報」）へ記録する。流れは自動で、読み取り → メニューのプレイリストの判定（トップメニュー〔タイトル番号 65535〕と最初の再生〔0〕から呼ばれ、通常のタイトルからは呼ばれないプレイリストを、種別が未判定なら MENU にする。メニューの背景ループは短いクリップを何十回もつないで本編と同じくらいの長さになることがあるので、本編の当てから外す）→ 作品の自動判定と話・パートの当て → 記録。当てが決まった盤（TV の話が当たり、どのプレイリストも候補が 1 話だけのとき、または作品単位のまとまりがただ 1 つに当たったとき）は確認を出さずに記録し、状態の欄に「記録しました：作品名 第 13〜16 話（4 話）」のように出す。トレイは開けない（読んだ後に盤を入れたままクレジットを撮るなどの作業があるため）。当てが決まらなかった盤（作品を決められない・話も本編も 1 つも当たらない・同じ尺の話が複数あって決めきれない・ディスク名だけで作品を決めた）は、止まった理由を頭に添えた要約の確認 1 回（OK / キャンセル）を出す。記録済みの盤は当て方・作品・品番を引き継いで確認なしで更新する（話も本編も当たっていない記録済みの盤は、もう一度作品を判定して当てる。決まらなければ選んであった作品は残す）。入れた直後の盤は回り始めのうちに読めなくなり、管理ファイルの一部が欠けることがあるので、どの盤にもあるもの（`index.bdmv`・`MovieObject.bdmv`・プレイリスト・クリップ情報・`STREAM`）が全部読めるまで、3 秒おきに 10 回まで読み直す。読み切れなければ記録せず、入れ直すよう知らせる。盤ごとの結果（記録・止まった、ディスク名・ディスク ID、当たった作品と話数、読み直しの回数、止まった理由）は `%LOCALAPPDATA%\precure-datastars\bd-read.log` にタブ区切りで 1 行ずつ足す。id.bdmv の無い盤で管理ファイルを 1 つも読めなかったときも、ハッシュの鍵を作らずに止める（何も読めなかったときのハッシュはどの盤でも同じ値になり、別の盤の記録を上書きするため）
   - **作品の自動判定と話・パートの当て**（`EpisodeLinkMatcher`）：全 TV 作品について、各プレイリストのチャプターの尺の並びを、その作品の各話のパートの円盤尺（`episode_parts.disc_length` を持つパートを `episode_seq` 順に並べたもの）の並びと突き合わせ、当たった話の数がいちばん多い作品を採る。1 つのプレイリストに複数の話が続けて入っている（全話連続）ときは先頭から順に話を当て、次に探す話は直前に当てた話の次の話数を優先する（当たった話が 1 つなら EPISODE、2 つ以上なら PLAY_ALL）。パート列の前後に余ったチャプターは余白（BLANK）、どの話にも合わないプレイリストは特典などの候補。同じ話は 2 つのプレイリストに当てず、複数の話が当たったときは「候補 N 話（要確認）」と添える。1 話も当たらなければ、映画など作品単位の作品（話を持たない）を、親の映画とその併映（`series.parent_series_id` で親にぶら下がる COFEATURE / SEGMENT の作品。上映順は `seq_in_parent`）のまとまりごとに上映時間（`series.run_time_seconds`）で当て（`FeatureLinkMatcher`）、当たるまとまりがただ 1 つなら親を `bd_discs.series_id` に入れ、当たったプレイリストとチャプターを FEATURE にして作品を `bd_playlists.series_id` / `bd_chapters.series_id` に入れる（話・パートは NULL）。併映が**独立して入っている**盤は作品ごとに上映時間にいちばん近い尺のプレイリストを当て、**繋がって入っている**盤（1 本のプレイリストに上映順で続く）はチャプターの尺を先頭から足して各作品の上映時間に合う切れ目でチャプターを振り分ける（すべての作品に上映時間があるときだけ。プレイリストの作品は親、前後の 30 秒以下のチャプター 2 つまでは余白）。許す差は上映時間の 5%（10 秒〜90 秒）。3 本立て（子がすべて SEGMENT）は、プレイリストに親のまとまり、チャプターに各作品を当てる。当たるまとまりが複数なら、ディスク名で決められる作品（下記）がその中にあればそれを採る。尺でどれにも当たらない（映画を初めて読んで上映時間がまだ無いときなど）ときは、ディスク名で決められる作品を `bd_discs.series_id` に入れる（本編のプレイリストの当ては「話とパートを当てる...」で行う）。それでも決まらなければ未判定のまま、「話とパートを当てる...」で作品を選ぶ（ダイアログはディスク名にいちばん近い作品を選んだ状態で開く）。**ディスク名で決める**（`SeriesNameMatcher`）：ディスク名（`bdmt_*.xml` の表示名。無ければボリュームラベル）と作品の正式タイトルを、NFKC で全角・半角をそろえて小文字にし、「DISC6」「Vol.2」のような番号を外して文字と数字だけにしてから、2 文字ずつの組の重なり（Dice 係数）で比べる（併映は親の映画にまとめる）。いちばん近い作品が円盤尺を持つ TV 作品（尺で当たらなかったと分かっている作品）でなく、近さが 0.6 以上で、円盤尺を持つ TV 作品を除いた 2 位と 0.1 以上離れているときだけ決める（TV の特典盤を同じ名前の映画と、BOX の盤を別の作品と取り違えないため）。作品単位の作品を選ぶと、そのまとまりが候補になり、行ごとに「作品」を選ぶ列が出る（プレイリストの行で選んだ作品はそのチャプターに引き継がれ、併映と続いているときはチャプターの行で選び直す。作品を選ぶと種別は FEATURE になる）。「自動で当てる」は上映時間のある作品を当てる。下に作品ごとの尺の表（作品／チャプターの合計／先頭の黒み〔秒、上下ボタン付き、既定 2。本編のプレイリストはクリップの先頭フレームから始まり、先頭の黒みはクリップに焼き込まれているので尺に含まれる〕／末尾の黒み〔秒、既定 1。本編の最後にも黒みが付いている〕／上映時間＝合計 − 先頭の黒み − 末尾の黒み／今の上映時間／上映時間に入れる）を出し、チェックした作品（既定ですべてオン）を OK → 「Blu-ray の情報を記録」のときに `series.run_time_seconds` へ入れる。作品の尺は、その作品だけが入っているプレイリストを優先して取る
   - **尺の比べ方**：チャプターの尺は Blu-ray の生の値をそのまま使う。話の最後のチャプター（ユニットの末尾）には 1 秒の余白が付いているので、話の最後のパートだけ DB の円盤尺 + 1 秒を期待し、ほかは円盤尺そのままと比べて ±1 秒を許す。巻の最初の話などは最初のチャプターの頭に 1 秒の黒が入っているので、話の最初のパートだけは 1 秒長い側にも許す（−1〜＋2 秒。`EpisodeLinkMatcher.ExpectedMs` / `IsWithinTolerance` / `EpisodeHeadBlackMs`）。DB の円盤尺は収録された映像の尺で、頭の黒も末尾の余白も含まない。パートの尺は DB（`episode_parts.disc_length`）を正とし、`episode_parts` は書き換えない
   - **手直し**：「話とパートを当てる...」で作品を選び直し、表で種別・話数・パート順を直せる（パート名には最後のパートに「＋余白 1 秒」と添え、チャプター尺との差が 1 秒を超えると赤。話の最初のパートは頭の黒の分だけ長い側にも許す）。差が 1 秒を超えるパートは「円盤尺の再計測の候補」として件数を出し、OK のときにも一覧で知らせる。直したら「Blu-ray の情報を記録」で記録し直す（確認 1 回）。一覧の「話 / パート」列に当て方が出る
   - **品番との結びつき**：「既存ディスクと照合 / 新規登録...」で盤に反映・登録したとき、`bd_discs.catalog_no` にその品番を入れる（未記録なら記録もする）。品番はディスクのデータには無い
5. **チャプターごとの m2ts の切り出し（ファイルサイズ・ビットレートの計測用）**：「チェックしたチャプターを m2ts で切り出し...」で、一覧でチェックしたチャプター行を 1 本ずつ別の m2ts に書き出す（`M2tsChapterCutter`）。チャプターごとのファイルサイズ・ビットレートを計測するための機能で、再エンコードもタイムスタンプの付け直しもせず、`STREAM/*.m2ts` のバイトをそのまま写す。DB は読み書きしない
   - **使える条件**：`BDMV/PLAYLIST` 配下の MPLS を指定したフォルダ全走査モードで読んだときだけ（DVD と単一プレイリストモードでは押せない。単一プレイリストモードはチャプターが隣のプレイリストの値に差し替わることがあり、位置がずれるため）
   - **位置の決め方**：プレイリストの PlayItem でチャプターの区間をクリップごとの時刻に直し、クリップ情報（`CLIPINF/*.clpi`）の EP map（I ピクチャの提示時刻 → ソースパケット番号）で m2ts の中の位置に直す。区間の始まり・終わりはその時刻以前でいちばん近いエントリポイントにそろえる（チャプターのマークはエントリポイントに打たれているので境目と一致する）。PlayItem の頭から始まる区間はクリップの頭から、PlayItem の終わりまで続く区間は OUT 時刻以降で最初のエントリポイント（無ければクリップの終わり）まで写すので、隣り合うチャプターの切り出しは重ならず、すべてつなぐと元の区間に戻る。1 つのチャプターが複数の PlayItem（クリップ）にまたがるときは各クリップの該当部分を順に 1 つのファイルへつなぐ。STC シーケンスが複数あるクリップは PlayItem の STC 番号の範囲のエントリポイントだけを見る。マルチアングルは主アングルだけ
   - **書き出し**：保存先フォルダを選ぶと、ファイル名 `{プレイリスト名}_ch{タイトル内のチャプター番号 2 桁}.m2ts`（例 `00000_ch03.m2ts`）で書き出す。保存先の空き容量が足りないときはやめ、同じ名前のファイルがあれば上書きしてよいか聞く。書きかけは `.part` に書き、終わったら名前を付け替える。書き出し中は状態の行に進み具合を出し、ボタンは「中止」になる（中止・失敗では書き終えたファイルは残し、書きかけは消す）。切り出し中はディスクの読み込みを受け付けない
   - **結果**：書き終えたら、各ファイルのバイト数・チャプターの尺・平均ビットレート（m2ts のバイト数 × 8 ÷ チャプターの尺。192 バイトのソースパケットの TP_extra_header 4 バイトを含む）を一覧で出す

##### Blu-ray PLAYLIST フォルダ全走査の仕様

`BDMV/PLAYLIST` 配下の `.mpls` を指定すると `MplsParser.ExtractTitlesFromBdmv` が以下を実行:

1. フォルダ内の `*.mpls` をファイル名昇順に列挙
2. 各 MPLS を `MplsParser.Parse(path, allowFallback: false)` でパースし、隣接 MPLS への自動フォールバックを抑止して個別解析結果を取得
3. 4 段のフィルタを順に適用:
   - **フィルタ A — 短尺ダミー除外**: プレイリスト総尺が既定 60 秒未満を除外（FBI 警告画面、配給会社ロゴ等）
   - **フィルタ B — ゼロ尺チャプター除外**: 章尺 < 1ms を除去
   - **フィルタ C — 境界極短チャプター除外**: 先頭・末尾の 500ms 未満チャプターを剥がす（黒みフレーム等）
   - **フィルタ D — 重複プレイリスト畳み込み**: `(総尺 ticks, マーク数)` を重複キーとし、同一キーの 2 個目以降を除外（anti-rip スキーム対策）
4. 残ったプレイリストを `MplsTitleInfo` として返却。チャプターの `Start` はタイトル先頭からの相対時刻に再計算

ListView 表示は DVD のフォルダ全走査と同一の階層形式:
- タイトルヘッダ行: `[00000.mpls]`（薄いグレー背景）
- チャプター行: 2 段インデント
- 末尾の除外サマリ行（除外があった場合のみ、グレー文字）: `短尺 X / 0ms Y / 境界極短 Z / 重複 W`
- 既定チェックは「総尺最大タイトル + そのチャプター」のみオン

`lblInfo` には `00000.mpls - (Blu-ray PLAYLIST scan) Titles: N Chapters: M Aggregated: hh:mm:ss.ff` の形式で集約サマリが表示される。集約総尺はフィルタ D で重複が畳まれた後の単純合計。しきい値は `MplsParser.ExtractTitlesFromBdmv` の引数で変更可能だが、現状の MainForm からは既定値（60 / 1 / 500）固定で呼ぶ。

##### DVD 解析の二段階ルーティング

`VIDEO_TS.IFO` を指定すると以下の優先順で処理:

1. **VMGI 経路（正攻法、優先）**: `VIDEO_TS.IFO` 先頭の `DVDVIDEO-VMG` シグネチャを確認後、TT_SRPT (Title Search Pointer Table、offset `0xC4`) を読んで論理タイトル一覧を取得。各タイトルについて対応 `VTS_NN_0.IFO` の VTS_PTT_SRPT (offset `0xC8`) から `(PgcNo, PgmNo)` ペアをチャプターごとに解決し、該当 PGC の Program 尺リストから各チャプターの再生時間を組み立てる。DVD プレイヤーがユーザーに見せる「タイトル/チャプター」構造と完全一致
2. **Per-VTS 経路（フォールバック）**: VMGI が読めない／TT_SRPT が壊れているディスク向け。物理 `VTS_NN_0.IFO` を全走査し、各 VTS の最長 PGC を「その VTS のタイトル本編」とみなして拾う

ListView のヘッダに `(DVD VMGI, hardlinked)` のように現在のスキャンモードと UDF ハードリンクの有無が表示される。

##### ゴミチャプター・ダミー VTS のフィルタ

| # | フィルタ対象 | しきい値 | 適用モード | 判断基準 |
|---|---|---|---|---|
| 1 | VTS 全体 | 最長 PGC < 5 秒 | Per-VTS のみ | メニュー/初期化用ダミー VTS を丸ごと除外 |
| 2 | ゼロ尺チャプター | duration < 1 ms | 両モード | 空 Cell や PGC 終端プレースホルダ |
| 3 | 境界の極短チャプター | duration < 500 ms かつ 先頭または末尾 | 両モード | 黒画面 1 フレームやナビゲーション用ダミー Cell。中央部の短チャプターは保持 |
| 4 | 重複タイトル | 同一 `(VtsNo, PTT列)` シグネチャが 2 回目以降 | VMGI のみ | ARccOS 系の anti-rip 保護、99 個のフィラータイトル対策 |

フィルタで除外されたチャプター数は ListView 末尾の「除外」行に表示される。

##### タイトル/チャプターのチェック選択

フィルタで除去しきれない「ユーザー視点で明らかに不要なタイトル」を手動で除外できるよう、ListView の各行にチェックボックスがついている:

- デフォルトで全行チェック済み
- タイトル行のチェックを外す → 配下チャプター全てが連動して外れる
- チャプター行を個別に外す → 親タイトル行は配下のチェック状態の OR
- 除外行（集計表示）のチェックは機能しない
- 「既存ディスクと照合 / 新規登録...」押下時に、チェックが残っているチャプターだけが `video_chapters` に投入される。`chapter_no` は投入対象のみで 1 から再採番
- `discs.num_chapters` と `discs.total_length_ms` も絞り込み後の値で計算し直して登録

##### ディスク総尺の集約ロジック

| 条件 | 集約方法 | 根拠 |
|---|---|---|
| タイトル 1 個 | 単純にそのタイトルの尺 | 場合分け不要 |
| タイトル複数 + VOB ハードリンク検出 | 最長タイトルの尺 | 同じ実データを別角度で複数ナビから見せている構造 |
| タイトル複数 + VOB 独立 | 全タイトル尺の合計 | 真に独立した多話収録 |

UDF ハードリンクの検出は、`VTS_*_1.VOB` のバイト数が全て同一かどうかで判定する。

#### C. トラックの内容編集（歌・劇伴への紐付け）

1. `PrecureDataStars.Catalog` を起動し、メニューから「トラック管理...」を選択
2. ディスクを選んでトラック一覧を開き、各トラックの**内容種別**を選択する
3. **ディスクのシリーズ所属**は、メニュー「商品・ディスク管理...」のディスク詳細エリアにある「シリーズ」コンボから変更できる。先頭の「(オールスターズ)」を選ぶと `series_id = NULL` として保存
4. 歌・劇伴マスタ側の新規作成は「歌マスタ管理...」「劇伴マスタ管理...」メニューから。両画面とも CSV 一括取り込み機能を搭載

#### C''. 商品・ディスク管理画面

「商品・ディスク管理...」は商品 1 件と所属ディスク群を 1 画面で編集する統合エディタ。トラック編集は扱わない（「トラック管理...」が担う）。

**画面構成**: 上下 2 段構成、上段（商品エリア）と下段（ディスクエリア）を上下に並べ、それぞれ左 60% に一覧、右 40% に詳細エディタを配置。下段の高さは 400 px に固定。

- **検索バー**（最上部）: 検索キーワード（品番／タイトル／略称／英語タイトルに部分一致）、検索・再読込ボタン
- **上段左ペイン（60%）**: 商品一覧。発売日昇順、同一日内は代表品番昇順。表示カラムは「発売日 / 品番 / タイトル / 種別 / 税込 / 枚数」
- **上段右ペイン（40%）**: 商品詳細エディタ。代表品番・タイトル・略称・英語タイトル・商品種別・発売日・税抜価格・税込価格＋自動計算ボタン・ディスク枚数・発売元・販売元・レーベル・Amazon ASIN (CD / デジタル)・備考。新規／保存／削除ボタンは右端に固定
- **下段左ペイン（60%）**: 所属ディスク一覧（組内番号・品番・ディスクタイトル・メディア）
- **下段右ペイン（40%）**: ディスク詳細エディタ（品番・組内番号・ディスクタイトル・略称・英語タイトル・シリーズ・ディスク種別・メディアフォーマット・MCN・総トラック数・ボリュームラベル・備考）

リサイズ時の左右 60:40 比率は `splitProduct.SizeChanged` / `splitDisc.SizeChanged` で都度自動再計算。下段の高さ 400 px は `splitMain.FixedPanel = FixedPanel.Panel2` で固定。

**ディスク詳細編集と物理情報の保全**: 本画面で編集できるのはタイトル系・組内番号・ディスク種別・メディアフォーマット・MCN・総トラック数・ボリュームラベル・備考のみ。`total_length_frames` / `total_length_ms` / `num_chapters` などの物理情報、CD-Text 系 8 列、`cddb_disc_id` / `musicbrainz_disc_id` / `last_read_at` は本フォームから編集できず、ディスク保存時に DB から既存値を引き直して自動引き継ぐ。

**税込価格の自動計算**: 「自動計算」ボタンで税抜価格と発売日から日本の標準消費税率を切り捨てで適用して税込価格を埋める（書籍・音楽・映像ソフト業界の実務慣例に合わせて端数切り捨て）。

| 発売日 | 適用税率 |
|---|---|
| 〜 1989-03-31 | 0% |
| 1989-04-01 〜 1997-03-31 | 3% |
| 1997-04-01 〜 2014-03-31 | 5% |
| 2014-04-01 〜 2019-09-30 | 8% |
| 2019-10-01 〜 | 10% |

商品保存時にも、税込価格が空で税抜価格が入っている場合は同じロジックで自動補完。既存レコードの一括補完は `db/utilities/backfill_products_price_inc_tax.sql`。

**配信音源の取り込みと再確認**: 商品のアルバムが YouTube にアートトラック（レーベルが配信した音源に YouTube がジャケット画像を付けて自動生成する公式動画）として出ていれば、その動画 ID をトラックごとに持ち、サイトの再生ボタンで鳴らす。ここに挙げる道具は YouTube Data API v3 で YouTube とやりとりする。API で取れない値（アルバムの再生リストの ID など）や、API より早く確かめられる所は、ブラウザで YouTube のページを開いて確かめる。

- **取り込み**：商品エディタにアルバムのプレイリスト ID（`OLAK5uy_...`、プレイリストの URL を貼ってもよい）を入れて「展開...」を押すと、プレイリストを展開し、DB のトラックと並び順を保ったまま対応付けた確認ダイアログを出す。埋め込み可否（`status.embeddable`）と地域制限（`contentDetails.regionRestriction`。日本で再生できない動画は「日本で再生不可」）もこのとき API で取る。対応表を確かめて「書き込む」で `tracks.youtube_art_track_id` / `youtube_embeddable` / `youtube_playability` / `youtube_published_at` / `youtube_checked_at` を書く（`youtube_published_at` は動画が YouTube に公開された時刻〔日本時間〕で、配信が始まった日として使う。書く直前に、最後に決まった動画 ID で取り直す）。「配信音源の一括取り込み」は対応表を見ずにまとめて書き、タイトルの合わない行が残った商品を `AMBIGUOUS` にする。
- **会員限定かどうか**：YouTube Music Premium 会員限定かどうかは Data API のどの項目にも現れないので、人が YouTube でその盤の曲を 1 つ開いて確かめ、確認ダイアログの「この盤は YouTube Music Premium 会員限定」で盤ごとに決める（会員限定かどうかはアルバム単位の配信条件で決まり、1 枚の中で混在しない）。チェック欄の初期値は前回の判断で、無ければ外れている。一括取り込みは前回の判断を引き継ぎ、無ければ未確認のまま書く。サイトは未確認を誰でも再生できる音源と同じに扱い、会員限定で再生できなかったときはプレイヤーがその場で検知する。
- **再確認**：Developer Policies III.E.4 は、保存した API データを 30 日以内に取り直すか消すかを求めている。`PrecureDataStars.ArtTrackRefresh` が割り当て済みの全動画を `videos.list` で問い合わせ直し（50 件 1 ユニット。全件で 70 ユニットほど。50 件ずつの要求を 8 本まで同時に送る）、埋め込み可否・地域制限・公開時刻・確認時刻を更新する（全行を 1 つのトランザクションで確定する）。応答に無い動画（削除・非公開）は割り当てを外す。公開中の動画が 1 回の応答から一時的に抜けることがあるので、応答に無かった動画だけをその場でもう一度問い合わせ、2 回とも無かったものだけを外す（抜けた 50 件ごとに 1 ユニット足す）。要求が時間切れ（30 秒）になったら、5 秒・15 秒の間を置いて 2 回まで問い合わせ直す。それでも時間切れの要求の動画は消えたかどうかが分からないので外さず、DB の値と確認時刻を前のまま残して次の回に確かめ直す（終了コードは 0 のままで、デプロイは止まらない。件数は出力に出る）。動画が消えた・埋め込めなくなった・日本で再生できなくなった商品は取り込み状態を `AMBIGUOUS` に戻すので、商品エディタの「展開...」で取り込み直す。人が決めた会員限定かどうかには触れない（地域制限が外れた音源は未確認に戻る）。API の不調で大量の動画が消えたように見えたときに割り当てをまとめて失わないよう、消える動画が 20 件か全体の 5% の多い方を超えたら書き込まずに止まる（終了コード 1）。`scripts/deploy.ps1` が本番デプロイの最初に流すので、ふだん手で動かすことはない。サイトは確認から 30 日を過ぎた音源に再生ボタンを出さず、その件数をビルド警告に出す。

```bash
dotnet run --project PrecureDataStars.ArtTrackRefresh -- --dry-run              # 書き込まずに結果だけ表示
dotnet run --project PrecureDataStars.ArtTrackRefresh                            # 確かめ直して書き込む
dotnet run --project PrecureDataStars.ArtTrackRefresh -- --allow-mass-removal   # 消えた動画が多くて止まったとき、中身を確かめたうえで通す
```

- **発売後に探す**：アートトラックは発売のおよそ 1 か月後に、トピックのチャンネル（「Release - Topic」など）へ自動で上がる。`PrecureDataStars.ArtTrackDetect` が、発売から 21〜90 日で取り込み状態が空の商品を、前に探してから 3 日あけて探す。配信のプレイリストと動画 ID は配信されている版 1 つにだけ入れるので、CD 以外のディスク（DVD・Blu-ray）を含む商品（CD+DVD 盤など）と、名前に「限定」を含む商品は探さない（配信の版は通常盤の側で結び付く）。ライブの会場などで配る特典の盤（種別「ライブ特典スペシャルCD」）、種別「ラジオ」の盤（Web ラジオの CD、Blu-ray などの特典のラジオ CD）、名前に「特典」を含む盤（特典ドラマCD など）は配信されないので探さない。ライブアルバム・CDえほん・ボーカルベストBOX・コレクションの種別も、配信の版が 1 盤も見つかっていないので探さない。アルバムのプレイリストは Data API の検索に出ず、トピックのチャンネルのアップロードの再生リストも取れないので、動画そのものを `search.list`（`type=video`、1 回 100 ユニット）で探す。まず商品の名前で 2 ページ探し、そこで相手の見つからない曲だけを「曲名＋商品の名前」で 1 回ずつ探し直す（商品の名前で 1 本も出なければ 1 曲目の題で 1 度だけ探す）。
  - 概要欄が「Provided to YouTube by」で始まる動画だけを取り、次の 4 つで照らす：概要欄のアルバム名＝商品の名前（字の幅・大小・空白・『』「」・【】と [] の違いはそろえる）、題＝トラックの表示タイトル（取り込みと同じ比べ方。版の名前〔(TVサイズ) など〕も含める）、長さ＝CD のトラックの長さ ±2 秒、概要欄の「Released on」＝発売日。照らすトラックは `sub_order = 0` の行のうちデータトラックを除いた全トラック
  - 全トラックがそろって合い、その商品の名前のアートトラックが余っていないときだけ、`tracks` の動画 ID・埋め込み可否・再生可否・公開時刻・確認時刻を書き、取り込み状態を `MATCHED` にする（プレイリスト ID は空のまま。再生可否は、日本で再生できない動画だけ `UNPLAYABLE`、ほかは未確認）。1 曲でも合わない・余るときは書かずに `AMBIGUOUS` にして知らせる。知らせには見つかったアートトラックを 1 本添えるので、そこからアルバムのプレイリストを開き、商品エディタの「展開...」で取り込む。同じ音源が別の商品（先行配信など）にもあると、YouTube の検索はその 1 本しか出さず、目当ての商品の動画が見つからないことがある
  - 商品の名前のアートトラックが 1 本も無ければ、探した時刻（`products.youtube_art_track_searched_at`）だけを書く。発売から 90 日を過ぎても見つからなかった商品（1 度でも探したもの）は `NOT_FOUND` にする
  - 1 回に使うユニットに上限がある（既定 3,000。日次の割り当て 10,000 は EpisodeLinkSync・ArtTrackRefresh と分け合う）。上限に届きそうになったら、残りの商品は書かずに次の回へ回す。見つからない商品は 1 点 300 ユニットほど、シングルは 300〜500、サウンドトラックは 2,000 前後使う
  - 書いた商品と、その曲のページ（`/products/{代表品番}/`・`/songs/{曲 ID}/`）は、ツールが `[queue] ` を頭に付けて出し、`scripts/scheduled-art-track-detect.ps1` が `scripts/index-queue-add.ps1` で検索エンジンへの送信の順番待ちに足す（理由「配信開始」）。知らせること（`[notice] ` の行）があったときと失敗したときは Windows の通知を出す。経過は `%LOCALAPPDATA%\precure-datastars\art-track-detect.log` に追記する。始めの Release のビルドは `scripts/build-lock.ps1` の鍵で、ほかの定時のタスクと重ならないように行う
  - `scripts/register-art-track-detect-task.ps1` で、毎日 5:40（6:00 の定時デプロイの前）に動くタスクを登録する。サイトに出るのは次の本番デプロイ

```bash
dotnet run --project PrecureDataStars.ArtTrackDetect -- --dry-run                        # 書き込まずに結果だけ表示
dotnet run --project PrecureDataStars.ArtTrackDetect -- --dry-run --product MJSS-09407   # 1 点だけ、日数と探した時刻を問わずに試す
dotnet run --project PrecureDataStars.ArtTrackDetect -- --budget 1500                    # 使うユニットの上限を変える（--today yyyy-MM-dd で基準の日も変えられる）
```
```powershell
.\scripts\scheduled-art-track-detect.ps1 -DryRun          # 書かずに 1 回探す（順番待ちにも足さない）
.\scripts\register-art-track-detect-task.ps1              # 毎日 05:40 に登録（-At で時刻を変える）
.\scripts\register-art-track-detect-task.ps1 -Unregister
```

**配信版の ISRC**: 同じ盤でも、配信では ISRC が CD と違う番号に振り直されていることがある（CD で別の盤と番号が重なっていた盤が、配信では直されているなど）。`PrecureDataStars.DeezerIsrcSync` が Deezer の公開 API（`https://api.deezer.com/`。認証なし、5 秒あたり 50 リクエストに収めて送る）から配信版の ISRC を取り、CD のトラック（媒体が CD のディスクの `sub_order=0` の親行。データトラックは除く）の `tracks.digital_isrc` と確認時刻 `digital_isrc_checked_at` に書く。CD と同じ値でも入れ、確認時刻が NULL のトラックは未確認。照らしたアルバムの id は `products.deezer_album_id` に残す。配信にだけある曲・配信限定の盤は、CD のトラックが無いので表せない。

- **アルバムの候補**：前回照らしたアルバム、品番から組んだ JAN（マーベラスの品番 `MJxx-NNNNN` は JAN が `4535506`＋数字 5 桁＋チェックデジット）で `/album/upc:` を引いたもの、CD の ISRC を 3 曲（先頭・中ほど・末尾）`/track/isrc:` で引いたときにその曲が入っているアルバム、の 3 つ。ISRC から引くのは、前の 2 つに「曲の並びが CD と同じで、CD の ISRC の半分以上が入っている」アルバムが無いときだけ。
- **決め方**：何枚目ごとの曲数が CD と同じで、曲の並びが入れ替わっていない（番号の違う位置に CD の別の位置の番号が来ていない）候補だけを採り、CD の ISRC との重なりがいちばん多いものに決める。重なりが同じなら前回のアルバム → JAN → ISRC の順に先にする（配信で番号が振り直された盤は、CD の ISRC からはそのアルバムに届かないことがあるため）。番号が CD と違う曲があっても採り、その曲も配信の番号で書く。ただし ISRC から引いて決めたアルバムに CD と違う番号があり、そのアルバムがほかの盤のもの（同じ回で CD と全曲同じ番号で決まった盤か、前回そのアルバムに決まった盤）なら書かない（CD+DVD 盤に、カラオケの番号だけが違う通常盤のアルバムが当たるため）。トラックは「何枚目（CD のディスクの並び）・何曲目（データトラックを除いた並び）」で突き合わせる。
- **書き込まない盤**：候補が無い（見つからない）、曲数か並びが CD と同じ候補が無い（配信ではカラオケが無いなど）、ISRC から引いたアルバムがほかの盤のもの（ほかの盤のアルバム）、ISRC から引いた候補どうしで中身が割れた（候補が割れた）盤は書かずに一覧に出す。一致した盤のうち配信版の ISRC が CD と違うものは、曲ごとに並べる。

```bash
dotnet run --project PrecureDataStars.DeezerIsrcSync -- --dry-run                       # 書き込まずに結果だけ表示
dotnet run --project PrecureDataStars.DeezerIsrcSync                                    # 照らして書き込む
dotnet run --project PrecureDataStars.DeezerIsrcSync -- --dry-run --product MJSA-01373  # 商品 1 点だけ
```

#### B'. 既存商品への追加ディスク登録フロー

CDAnalyzer / BDAnalyzer から、既に登録済みの商品に対して**新しいディスクだけを追加登録**するフロー。BOX 商品の Disc 2 / Disc 3 を後から流し込む運用や、特典 CD・特典 DVD を本編商品にぶら下げて登録するケース向け。

**起動経路**:

1. CDAnalyzer / BDAnalyzer で対象ディスクを読み取り、「既存ディスクと照合 / 新規登録...」を押す（CDAnalyzer は読み取りのあと候補が 1 点に絞れなければ自動で `DiscMatchDialog` が開く）
2. `DiscMatchDialog` のグリッドから、追加先 BOX に既に登録されているディスクを 1 つ選択（自動照合候補が 1 件のみ・手動検索結果が 1 件のみの場合は先頭行が自動選択された状態で表示）
3. **「選択したディスクの商品に追加」**ボタンを押下（ディスク未選択時は Disabled）
4. `ConfirmAttachDialog` が開き、商品情報・所属ディスク・シリーズコンボ・新ディスクの品番入力（次の品番候補が初期値・全選択状態）を 1 画面で確認 → 「追加して登録」で完了

**`ConfirmAttachDialog` の操作**:

- **商品情報（読み取り専用）**: 代表品番 / タイトル / 発売日 / 現在の枚数
- **所属ディスクのプレビュー**: その商品に既に登録されているディスクが下段グリッドにプレビュー表示（組内番号 / 品番 / タイトル / メディア / `series_id`）
- **組内番号は自動再採番**: 登録時に商品配下の全ディスクを品番昇順（`StringComparison.Ordinal`）でソートし、1, 2, 3, … と振り直す
- **シリーズの継承**: シリーズコンボの先頭は「(既存ディスクから継承)」が既定で選択され、所属ディスクの先頭の `series_id` を自動採用。ラベル右側に「（継承元: 〇〇）」と継承元シリーズ名が表示される
- **品番入力**: 「新ディスク品番」テキストボックスに、商品配下で品番昇順末尾のディスク品番末尾を +1 した値が初期値・全選択状態で入る（例: `KICA-1234` → `KICA-1235`、`KICA-9999` → `KICA-10000`、元の桁数を維持してゼロパディング）。末尾が数字でない品番は元の値をそのまま提示。AcceptButton = btnAttach。空欄での確定はブロック
- **タイトル候補の自動計算**: 起動時、所属ディスクの先頭の `Title`（非空）を `InheritedDiscTitle` に格納し、呼び出し側が新ディスクの `Title` 初期値として上書きする（CD-Text や VolumeLabel 由来の暫定タイトルを正規タイトルで置き換える狙い）

**確定後の登録処理**: 「追加して登録」ボタン押下で `DiscRegistrationService.AttachDiscToExistingProductAsync` が呼ばれ、次の順序で DB 更新:

1. 指定の `productCatalogNo` で `Product` を取得（無ければ例外）
2. **新ディスクの品番が DB 上に既存していないかを事前検証**。`DiscsRepository.GetByCatalogNoAsync` で既存レコードがヒットしたら `InvalidOperationException("品番 [XXX] は既に登録されています。別の品番を指定してください。")` を送出（論理削除済みもヒット扱い）
3. 新ディスクの `product_catalog_no` を既存商品に固定
4. 既存ディスク + 新ディスクを品番昇順にソートし、1 始まり連番で再採番。採番値が変わる既存ディスクは `DiscsRepository.UpdateDiscNoInSetAsync` で `disc_no_in_set` のみ更新
5. 既存所属ディスク数 + 1 を `Product.disc_count` に反映
6. 新ディスク本体を `DiscsRepository.UpsertAsync`
7. CD ならトラック群、BD/DVD ならチャプター群を一括登録

#### C'. ディスク・トラック閲覧画面（読み取り専用）

「ディスク・トラック閲覧」はディスク → トラックを翻訳済みの表示値で一覧する参照専用ビュー。

**画面構成**:

- **ツールバー**（最上部）: 検索キーワード（品番 / タイトル / シリーズ名に部分一致）、シリーズ絞り込みドロップダウン、再読込ボタン、件数表示
- **ディスク一覧**（上段、SplitContainer）
- **トラック一覧**（下段、SplitContainer。ディスク選択に応じて更新）

外周 10 px の余白、上下ペインの分割バーは若干太め。上下ペインはウインドウのリサイズに合わせて常に縦方向半々（`splitMain.SizeChanged` で都度書き戻し）。

**ディスク一覧のカラム**:

| カラム | 幅 | 内容 |
|---|---|---|
| 品番 | 110 | `discs.catalog_no` |
| タイトル | Fill | `discs.title` 優先、無ければ所属商品タイトル |
| シリーズ | 140 | シリーズの略称（無ければ正式名） |
| 商品種別 | 100 | `product_kinds.name_ja`（翻訳値） |
| メディア | 70 | `discs.media_format`（CD/BD/DVD 等） |
| 発売日 | 100 | 所属商品の `release_date`。`yyyy-MM-dd` 表記 |
| 枚数 | 70 | 2 枚組以上のときのみ `n / m` 形式で表示。単品は空欄 |
| トラック数 | 75 | `discs.total_tracks` |
| 総尺 | 95 | M:SS.fff 形式。CD は `total_length_frames`、BD/DVD は `total_length_ms` から算出。NULL なら `—` |

MCN カラムは持たない（MCN は `DiscsEditorForm` のディスク詳細エリアで閲覧・編集）。

**トラック一覧のカラム**:

| カラム | 幅 | 内容 |
|---|---|---|
| # | 52 | トラック番号。`sub_order=0` は番号のみ、`sub_order>=1` は `"24-2"` の枝番（右寄せ） |
| 種別 | 70 | `track_content_kinds.name_ja` |
| タイトル | 220 | 下記「タイトル解決・BGM 集約ルール」 |
| アーティスト | 180 | SONG は歌唱者→CD-Text、BGM は空欄、その他は CD-Text |
| 作詞 | 110 | SONG は `songs.lyricist_name`、BGM/その他は空欄 |
| 作曲 | 110 | SONG は `songs.composer_name`、BGM は `bgm_cues.composer_name`、その他は空欄 |
| 編曲 | 110 | SONG は `songs.arranger_name`、BGM は `bgm_cues.arranger_name`、その他は空欄 |
| 尺 | 90 | M:SS.fff（右寄せ）。`length_frames` があれば 1/75 秒精度で算出、無ければ BGM cue の秒数にフォールバック |
| 備考 | Fill | `tracks.notes` |

ISRC カラムは持たない（ISRC は `DiscsEditorForm` のトラック詳細で閲覧・編集）。

**タイトル解決・BGM 集約ルール**: BGM 以外の集約は行わない。

- **SONG**: `track_title_override` → (`variant_label` または親曲名) + ` [サイズ]` + ` [パート]` → `cd_text_title`
- **BGM（単独 sub_order 行）**: 主タイトル（`track_title_override` → `cd_text_title` → `menu_title` → `m_no_detail` の優先順）に、`(m_no_detail [menu_title])` の注釈を後置
  - 例: `track_title_override = "決戦のテーマ"` / `m_no_detail = "M220b Rhythm Cut"` / `menu_title = "戦闘・危機一髪"` のとき → `決戦のテーマ (M220b Rhythm Cut [戦闘・危機一髪])`
  - `menu_title` が NULL のときは `{主タイトル} (m_no_detail)` のみ
  - `bgm_cues` の JOIN が外れた場合は注釈部を付けず主タイトルのみ
  - **`is_temp_m_no = 1` の行（仮 M 番号）**は閲覧 UI で `m_no_detail` を非表示
- **BGM（同一 track_no で sub_order が複数：メドレー構成）**: sub_order 全行を 1 行に集約。主タイトルは `sub_order=0` 行のものを採用、注釈部には全 sub_order 行の `m_no_detail [menu_title]` を ` + ` 区切りで連結
- **DRAMA / RADIO / LIVE / TIE_UP / OTHER**: `track_title_override` → `cd_text_title`。sub_order 複数行がある場合は別行で表示し、`#` に枝番

**尺整形ルール**:

- `length_frames`（CD-DA、1/75 秒）があれば: 秒 + ミリ秒（1 フレーム = 1000/75 ≒ 13.333 ms、丸めで 1000 ms 到達時は秒を 1 繰り上げ）
- `length_frames` が無く `length_seconds` / `total_length_ms` があれば: そのミリ秒値または秒値（ミリ秒値は `.000` 固定）
- どれも無ければ: `—`

#### C'''. 歌マスタ管理画面

「歌マスタ管理...」で `songs`（メロディ + アレンジ単位の曲マスタ）と `song_recordings`（歌唱者バージョン）の 2 階層を編集。

**画面構成**:

- **検索バー**（最上部）: タイトル／かなの部分一致テキスト、シリーズ絞り込み、音楽種別絞り込み、検索ボタン、CSV取り込みボタン
- **上段**: 左に曲一覧、右に曲詳細（タイトル・かな・音楽種別コンボ・シリーズコンボ・作詞名・作詞名かな・作曲名・作曲名かな・編曲名・編曲名かな・備考）
- **下段左**: 選択中曲の歌唱者バージョン一覧 / バージョン詳細（歌手名・歌手名かな・バリエーションラベル・音楽種別・出典シリーズ・公式 YouTube URL・備考。公式 YouTube 欄はダブルクリックでブラウザを開く）
- **下段右**: 選択中バージョンの収録ディスク・トラック一覧（読み取り専用）

**入力補完**: 作詞・作曲・編曲・歌手のテキストボックスに `AutoCompleteSource.CustomSource` で既存マスタのユニーク氏名一覧を注入。`AutoCompleteMode.SuggestAppend` により 1 文字目から候補ドロップダウンが表示される。

**CSV 一括取り込み**: 「CSV取り込み...」でファイル選択 → 2 段階で進む:

1. **ドライラン**: 実書き込みは行わず、行数集計（新規／更新／スキップ）と警告メッセージ（最初の 10 件）を確認ダイアログで表示
2. **本実行**: 「はい」で確定すると同じパースで UPSERT。既存判定は `(title, series_id, arranger_name)` の三要素キー

CSV ヘッダ仕様（UTF-8、カンマ区切り、ヘッダ行必須、ダブルクォート囲み可）:

```csv
title,title_kana,series_title_short,lyricist_name,lyricist_name_kana,composer_name,composer_name_kana,arranger_name,arranger_name_kana,notes
```

| 列 | 必須 | 解釈 |
|---|---|---|
| `title` | ◯ | 空ならスキップ＋警告 |
| `title_kana` | | そのまま格納 |
| `series_title_short` | | `series.title_short` 完全一致 → `series.title` 部分一致の順で解決。未解決時は `series_id = NULL`（オールスターズ扱い）＋警告 |
| `lyricist_name` 〜 `arranger_name_kana` | | そのまま格納 |
| `notes` | | そのまま格納 |

> `music_class_code` は `song_recordings` 側で管理する仕様のため、歌マスタ CSV 取り込みでは扱わない。CSV に含まれていても無視して取り込みは継続される（後方互換、列の存在自体は許容、値は使われず警告のみ出力）。録音バージョンごとの種別は Catalog GUI で個別設定。

サンプルは `docs/csv-templates/songs_import_sample.csv`。

#### C''''. 劇伴マスタ管理画面

「劇伴マスタ管理...」で `bgm_cues`（劇伴の音源 1 件 = 1 行、複合 PK `(series_id, m_no_detail)`）と関連 `bgm_sessions` / `bgm_sections` を編集。

「映画 BGM リスト管理...」で映画作品専用の `movie_bgm_cues` を編集（`MovieBgmCuesEditorForm`）。映画にはセッション・パートの概念が無く、その映画固有の M ナンバー文字列・順序（`seq`）・サブ順序（`sub_seq`）・区分（`track_content_kinds` 共用）と、未使用（音源はあるが本編未使用）・欠番（そもそも未制作）の排他 2 フラグを持つ。シリーズ選択コンボには映画系 kind（`MOVIE` / `MOVIE_SHORT` / `SPRING` / `EVENT`）のシリーズのみを表示。保存時に未使用と欠番の同時設定を検出して弾く。映画系シリーズの詳細ページ（SiteBuilder 生成）には、1 件以上あるとき「BGM リスト」セクションを描画し、欠番行は M 番号・曲名を出さず「（欠番）」表示、未使用行は淡色＋「（未使用）」注記。

**画面構成**:

- **検索バー**（最上部）: シリーズフィルタ、セッションフィルタ、検索キーワード、検索ボタン、CSV取り込みボタン
- **中段**: 左に劇伴一覧、右に詳細（シリーズ・セッション・セクション・M番号詳細・M番号分類・メニュー名・作曲者・作曲者かな・編曲者・編曲者かな・尺(秒)・仮 M 番号フラグ・仮番号を採番ボタン・欠番フラグ・備考）
- **下段**: 選択中キューの収録ディスク・トラック一覧（読み取り専用）
- **構造化クレジット**（詳細の下）: 作曲・編曲（`bgm_cue_credits`）と歌い手（`bgm_cue_singers`）の連名の表示と「編集...」。作曲・編曲の編集ダイアログは歌の作家と同じもので、名義ごとの所属（会社名義の選択か自由記述）と所属の出し方に加え、名義を持たない文字だけの行（「文字の行」にチェックして「不詳」などを入れる）を入れられる

**セクション**: セッション内の区分（サントラ封入の BGM リストにある「<アイテム関連BGM>」「<情景描写BGM>」等の小見出し）。セクションコンボには編集側で選択中のセッションに属するセクションだけが並び、先頭の「(なし)」で所属なし（`section_no` = NULL）になる。1 つのセッション内で所属ありと所属なしの音源は混在させない運用。セクション自体の追加・改名・削除は「マスタ管理 → 劇伴・セクション」タブで行う。

**仮 M 番号フラグ（`is_temp_m_no`）**: M 番号が判明していない劇伴音源は、内部的に `_temp_034108` のような暫定 PK を `m_no_detail` に入れて管理する運用がある。`is_temp_m_no` カラムでこの「仮番号運用中」を明示することで画面ごとに表示挙動を切り替える。

| 画面 | 仮番号行の扱い |
|---|---|
| 劇伴マスタ管理 | チェックボックスとして可視化、`m_no_detail` は素のまま表示・編集可 |
| ディスク・トラック閲覧 | `m_no_detail` を非表示にし、フォールバック候補からも注釈からも除外 |
| トラック管理の BGM 候補リスト | 既定で除外。「仮番号を候補に含める」チェックで明示的に含められる |

**仮番号採番ボタン**: 編集中シリーズ配下の既存 `_temp_NNNNNN` 連番から次の値（6 桁ゼロ埋め）を自動生成して `m_no_detail` フィールドに投入し、フラグもオンになる。既存連番に欠番があっても詰めず、最大値 + 1 を返す（`BgmCuesRepository.GenerateNextTempMNoAsync`）。

**欠番フラグ（`is_missing`）**: 番号としては存在するが音源が制作されていない M 番号を登録するためのフラグ。欠番の行には M 番号・セッション・セクションを入れ、メニューは判明していれば入れる（メニューだけ決まって制作されなかった番号と、メニューも無い番号の両方がある）。作曲・編曲・尺は空のまま。音源が無いのでトラック管理の劇伴候補には出ない。公開サイトの劇伴詳細ではグレー地・点線枠のカードに「欠番」バッジで出し、曲数・バージョン数・劇伴件数からは除く。

**CSV 一括取り込み**: 歌マスタ同様、ドライラン → 本実行の 2 段階。`session_name` がシリーズ内で未登録なら自動採番（既存最大 `session_no` + 1）して `bgm_sessions` を新規作成。`m_no_detail` が空欄でも `is_temp_m_no` フラグが立っていれば `_temp_NNNNNN` を自動採番してインサート（フラグが偽で空欄の行はスキップ＋警告）。CSV では `bgm_sessions.caption` は扱わず、自動採番で新規作成されたセッションでは `caption` は NULL。`caption` の編集は「マスタ管理 → 劇伴・セッション」タブで個別に行う。`section_name` を指定した行は、解決したセッション内で同名のセクションを探し、未登録なら自動採番（セッション内の既存最大 `section_no` + 1）して `bgm_sections` を新規作成して所属させる。空欄ならセクション無し。

CSV ヘッダ仕様:

```csv
series_title_short,m_no_detail,session_name,section_name,m_no_class,menu_title,composer_name,composer_name_kana,arranger_name,arranger_name_kana,length_seconds,is_temp_m_no,is_missing,notes
```

| 列 | 必須 | 解釈 |
|---|---|---|
| `series_title_short` | ◯ | 未解決時は行スキップ＋警告 |
| `m_no_detail` | △ | 空欄かつ `is_temp_m_no=1` なら自動採番、それ以外で空欄ならスキップ＋警告 |
| `session_name` | | 未登録なら同シリーズ内で自動採番して新規作成 |
| `section_name` | | 未登録なら同セッション内で自動採番して新規作成。空欄ならセクション無し |
| `length_seconds` | | 数値化できなければ NULL＋警告 |
| `is_temp_m_no` | | `1` / `true` / `yes` / `y` / `t`（大小無視）を真、それ以外を偽。既定は偽 |
| `is_missing` | | 欠番フラグ。真偽値の解釈は `is_temp_m_no` と同じ。既定は偽 |
| その他 | | そのまま格納 |

サンプルは `docs/csv-templates/bgm_cues_import_sample.csv`。

#### C'''''. マスタ管理画面

「マスタ管理」で小マスタ群を 1 画面の TabControl で編集。タブ構成:

| タブ名 | 対象テーブル | 主キー |
|---|---|---|
| 商品種別 | `product_kinds` | `kind_code` |
| ディスク種別 | `disc_kinds` | `kind_code` |
| トラック内容 | `track_content_kinds` | `kind_code` |
| 曲・音楽種別 | `song_music_classes` | `class_code` |
| 曲・サイズ種別 | `song_size_variants` | `variant_code` |
| 曲・パート種別 | `song_part_variants` | `variant_code` |
| 劇伴・セッション | `bgm_sessions` | `(series_id, session_no)` |
| 劇伴・セクション | `bgm_sections` | `(series_id, session_no, section_no)` |

各タブは上半分にグリッド、下半分に編集フォームと操作ボタン。`bgm_sessions` / `bgm_sections` を除く 6 つのマスタタブは共通レイアウト（`BuildTab` ヘルパで生成）で、以下のボタンを縦並びに 4 つ持つ:

- **新規**: フォーム入力欄を空にし、グリッド選択を解除
- **保存 / 更新**: 入力欄のコードに基づいて UPSERT（同コードがあれば更新、なければ INSERT）
- **選択行を削除**: グリッドで選択中の行を削除（FK で参照されている場合は失敗）
- **並べ替えを反映**: 行ドラッグ&ドロップで変更したグリッド上の並び順を、`display_order` カラムに `1, 2, 3, ...` として一斉反映

#### クレジット編集（3 ペイン構成）

- **左ペイン**: scope（SERIES / EPISODE）の絞込み、シリーズ・エピソードの選択コンボ、クレジット一覧 ListBox、新規クレジット作成・話数コピーボタン、選択中クレジットのプロパティ編集（presentation / part_type / 備考）と「プロパティ保存」「クレジット削除」ボタン
- **中央ペイン**: 階層ツリーと「+ カード」「+ Tier」「+ Group」「+ 役職」「+ ブロック」「+ エントリ」「↑」「↓」「✖ 削除」のツリー編集ボタン群、画面下に「💾 保存」「✖ 取消」
- **右ペイン**: ツリーで選択したノードに応じて切り替わる。Block 選択時は `BlockEditorPanel`（col_count / block_seq / leading_company_alias_id / notes の編集と「適用」ボタン）、Entry 選択時は `EntryEditorPanel`（種別ごとの入力 UI と「保存」「削除」ボタン）

#### 編集の流れ（Draft セッション方式）

1. クレジットを選択すると、`CreditDraftLoader` が DB から全階層を読み込んで Draft セッションをメモリ上に構築
2. ユーザーがツリーやパネルで操作（追加・編集・削除・並べ替え・DnD 移動）すると、すべて Draft オブジェクトに反映され、DB は触らない
3. 未保存変更があると、ツリー背景色が薄い黄色、ステータスバー末尾に「★ 未保存の変更あり」が表示され、画面下部の「💾 保存」「✖ 取消」が Enabled
4. 「💾 保存」を押すと `CreditSaveService` が 5 フェーズ（**1A** エントリ削除 → **2** 新規 → **3** 更新 → **1B** ブロック以上の親階層削除 → **4** seq 整合性）を 1 トランザクション内で実行。失敗すれば全体ロールバック
5. 「✖ 取消」を押すと現在の Draft を破棄して DB から再読み込み

#### 話数コピー（シリーズ跨ぎ対応）

新シリーズの第 1 話を作成する際、前作の OP / ED を丸ごと複製してから差分編集するワークフロー:

1. コピー元クレジットを左ペインで選択 → 「📋 話数コピー...」ボタン
2. `CreditCopyDialog` でコピー先のシリーズ・エピソード・presentation・part_type・備考を指定（クレジット種別はコピー元と同じで固定）
3. コピー先に同種クレジットが既に存在する場合は「上書き／中止」を選ぶ（上書き時は既存を即時論理削除）
4. `CreditDraftLoader.CloneForCopyAsync` がコピー元を読み込んで配下を全部 `State = Added` で deep clone し、コピー先 Draft を構築
5. 画面がコピー先 Draft に切り替わる。内容を確認・編集してから「💾 保存」で 1 トランザクション INSERT

#### HTML プレビュー

クレジット編集中、テンプレ展開後の完成形を確認するため、左ペインの「🌐 HTMLプレビュー」ボタンを押す:

- 非モーダルの新ウィンドウが画面右側に開き、選択中のクレジット（エピソードスコープなら同エピソードの OP / ED 等を縦に並べて）を `WebBrowser` コントロールで HTML 表示
- シリーズ書式上書き（`series_role_format_overrides`）があればそれを優先、無ければ `roles.default_format_template` の DSL を `RoleTemplateRenderer` で展開
- テンプレが未定義の役職は「役職名 + 配下エントリの右並び表」のフォールバック表示
- Card / Tier / Group / Block の階層は CSS の枠線とインデントで視覚的に区切る
- プレビューを開いたままクレジット切替・保存・取消をすると、自動的に追従して再描画
- 未保存 Draft がある場合は確認ダイアログ（プレビューは DB ベース描画のため編集途中状態は反映されない）

#### 未保存ライフサイクル管理

未保存変更がある状態で別操作（クレジット切替・シリーズ／エピソード切替・フォーム閉じ）を行おうとすると、3 択の確認ダイアログ:

- **保存して続行**: 現在の Draft を保存してから次の操作へ進む
- **破棄して続行**: 現在の Draft を破棄して次の操作へ進む
- **キャンセル**: 操作を取りやめて元の状態に戻る（lstCredits の選択を元のクレジットへ復帰）

#### クレジット一括入力

左ペイン下部の「📝 クレジット一括入力...」ボタンで開く。ツリー右クリック「📝 一括入力で編集...」メニューでも選択スコープ（クレジット全体／カード／ティア／グループ／役職）の中身を編集できる。

| モード | 起動方法 | 動作 |
|---|---|---|
| `AppendToCredit` | 左ペイン「📝 クレジット一括入力...」ボタン | クレジット全体の構造差分検出モード。起動時に現状全文を `CreditBulkInputEncoder.EncodeFullAsync` で逆翻訳した文字列が初期値として入る。適用時は旧テキストと新テキストの構造差分を検出して、変わった末端だけ Modified / Added / Deleted で反映。Block 内 Entry は LCS マッチングで行入れ替えを `entry_seq` 更新の Modified として拾う |
| `ReplaceScope` | ツリー右クリック「📝 一括入力で編集...」 | 選択スコープの中身を置換。起動時に既存内容を `CreditBulkInputEncoder` で逆翻訳した文字列が初期値として入る。スコープ配下を全 DELETE → 全 INSERT する全置換セマンティクス |

**書式の要点**:

- 行末コロン `XXX:` で役職開始、空行で同役職内のブロック区切り、`-` / `--` / `---` / `----` でブロック・グループ・ティア・カード区切り、タブ区切りで `col_count` 並び、`<キャラ>声優` で CHARACTER_VOICE
- ティアは 1 カードに最大 9 段（`tier_no` 1〜9、`CreditCardTier.MaxTierNo`）。2 列に並んだ役職の左の列・右の列と、その下の中央に置かれた役職のように、横位置の違うまとまりごとに段を分ける。流れるクレジットは横位置が変わるたびに段を足す。10 段目以降の `---` は適用ブロック警告になる
- `@pos=XY` 単独行で、いまのティアの画面の上での位置を入れる。X は縦（`T`＝上 / `M`＝中 / `B`＝下）、Y は横（`L`＝左 / `C`＝中央 / `R`＝右）で、ティア区切り `---` の直後（1 つ目のティアはカードの頭）に書く（例: `@pos=TL`）。縦・横の 2 文字以外は適用不可の警告。逆翻訳では位置のあるティアの頭に出す
- `[屋号#CIバージョン]` で LOGO エントリ（最右の `#` で屋号と CI バージョンに分解、屋号下のロゴから引き当て）
- 行頭 `🎬`（U+1F3AC、絵文字）で本放送限定エントリ（`is_broadcast_only=1`）
- 行頭 `& `（半角アンパサンド + 半角SP）で直前エントリと A/B 併記（保存時に `parallel_with_entry_id` 解決）
- 行頭 `&{前|後|small} ` で、併記に加えて名前の前・後ろに付く字（`parallel_prefix` / `parallel_suffix`）と小さい字で描く指定（`parallel_small`）を入れる。後ろの字と `small` は省略可。声の出演で 1 人の声優に役名が 2 つ並ぶ画面に使う（「ダークマター／クマタ」なら 2 つ目を `&{／} <クマタ>声優`、「野乃はな（キュアエール）」なら `&{（|）|small} <キュアエール>声優`）。役名はそれぞれのキャラの名義で持つ。サイトのクレジットの表と Catalog のプレビューでは、併記のエントリを独立した行にせず、相手の行の役名の升に前後の字つきで並べ（小さい字の指定は `<small>`）、声優は 1 人だけ出す。集計は両方のキャラに数える。逆翻訳では、前後の字か小さい字の指定があればこの形で、無ければ `& ` で書き出す
- 行頭 `~{ユニット名#p<名義ID>} `（`<キャラ>声優` の行だけ）で、役名の後ろに小さいカッコで出すキャラのユニット（`character_unit_alias_id`）を入れる。劇中のユニットに属するキャラの役名が「ヤギ（サファリア）」のように出る画面に使う（`~{サファリア#p9001} <ヤギ>松井 暁波`）。ユニットは persons 行を持たない名義で、メンバー（キャラと声優の組）は `person_alias_members` に持つ。ユニットは名義 ID で直に指し、`#p` の前のユニット名は人が読むための添え書き。サイトのクレジットの表と Catalog のプレビューでは、役名の後ろにユニットの名義を小さいカッコで出す（リンクは付けない）。逆翻訳では、ユニットがあればこの形で書き出す
- 行末 ` // 備考` で当該エントリの `notes` 設定
- `@cols=N` で当該ブロックの `col_count` を明示指定
- セル全体を `@blank` と書くと空きの升（`entry_kind = 'BLANK'`）。複数列のブロックで、画面の並びの途中に何も書かれていない升の位置に置く（例: 2 列のブロックの 2 行目の左だけが空いているなら `@blank<TAB>ディノ・サントス`）。タブの間を空けただけのセルは読み飛ばすので、空きの升は必ず `@blank` で書く。行頭のセルが `@blank` の行はディレクティブ行ではなくエントリ行として読む。逆翻訳でも空きの升は `@blank` で書き出す。ツリーでは `⬜ [BLANK]`「（空き）」と出す
- `@heading_series=N` / `@heading=文字` で当該ブロックの先頭に出す見出しを指定（ブロックの最初のエントリより前に書く）。`@heading_series` は見出しにする作品の `series_id`（サイトでは作品ページへのリンクになり、表示文字は作品の正式タイトル）、`@heading` は画面どおりの見出しの文字（作品の正式タイトルと表記が違うときの表示文字、または「特別出演」など作品ではない見出し）。複数の作品のキャラクターが並ぶ映画の声の出演で、作品ごとのまとまりの頭に作品名を出すのに使う。同じ位置に `@heading_italic` を書くと、その見出しを画面どおり斜体で出す（`credit_role_blocks.heading_italic`。サイトのクレジットと Catalog のプレビューは見出しを `span.block-heading-italic` で囲み、ツリーの見出しのラベルに「（斜体）」を添える）
- `@leading_text=文字`（`[[屋号]]` と同じ位置、ブロックの最初のエントリより前）で、会社のデータを作らない文字だけの筆頭の団体を指定する（`credit_role_blocks.leading_text`。「いこーよ・アンバサダーのみなさん」など）。表示は `[[屋号]]` と同じく団体の名前を 1 行に出して下の名前を字下げし、リンクは付けない。同じブロックに `[[屋号]]` とは書けない
- 筆頭に 2 社が連名で出るときは、`[[屋号]]` の行を `[[1 社目]]間の字[[2 社目]]後ろの字` と書く（`credit_role_blocks.leading_company2_alias_id` / `leading_company_separator` / `leading_company_suffix`）。「スタジオトゥインクル/AMGA 撮影班」は `[[スタジオトゥインクル]]/[[AMGA]] 撮影班`。2 社目なしで後ろの字だけなら `[[AMGA]] 撮影班`。間の字・後ろの字は空白も画面の字として持ち（行末の空白は落ちる）、角括弧とタブは書けない。逆翻訳も同じ 1 行で書き出す
- `[[屋号]]` の行のすぐ後の `@leading_not_on_screen` で、その筆頭の会社が画面にはクレジットされていない（クレジット漏れ）ことを示す（`credit_role_blocks.leading_company_not_on_screen`）。表示は括弧で包む
- ブロックの区切りの後、最初のエントリより前の `@continues_previous` で、そのブロックを前のブロックの続きにする（`credit_role_blocks.continues_previous`）。画面では空行なしで続くのに途中の行だけ升の数が違うとき、その行を別のブロックにして付ける。表示はブロックの間の空きを入れない。役職の最初のブロックには付けられない
- 人物名・声優名の `名義|画面の表記` は、画面に出た人物名の表記揺れ。`ロメオ・アンニョンヌエボJr.|ロメオ・アンニョンヌエボ Jr.` のように書くと、名義は `|` の左側で引き当て、右側を `credit_block_entries.person_display_text` に持つ。名義と空白・中黒・記号の有無や位置だけが違うときに使い、字そのものが違うときは名義を足す。誤記の `×` と併せるときは `名義×誤記|画面の表記` の順
- 人物名・声優名を名前だけ（`#alias_id` の明示・`*X` の強制新規・`旧 => 新` の書き替えでない）で書き、既存の名義に当たったとき、その名義の人物が次のどちらかなら、テキストを Draft に反映せずに止め、警告ペインに理由を 1 件出す（`CreditBulkApplyService.CheckPersonJobGuardsAsync`）。同じ名前の別の人へ取り違えてつながないための点検で、同じ人なら `名前#alias_id`、別の人なら `*名前` に書き直すと通る
  - 見分けの添え書き（`persons.disambiguation`）が付いている
  - 今回の仕事の区分がその人物のこれまでの仕事に無い。区分は声・スタッフ・音楽の 3 つで、数え方は `PersonAliasesRepository.GetPersonJobGuardByAliasAsync`。声は、声の出演の行、役職が声の出演の名前だけの行（ナレーションなど）、キャラの声として歌った行。音楽は、音楽の筋のクレジットの役職（音楽・選曲・音楽プロデューサー・作曲・作詞など。`PersonAliasesRepository.MusicRoleCodes`）、盤のクレジット、作詞・作曲・編曲、劇伴のクレジット、本人の名義の歌。スタッフはそれ以外のクレジットの役職。これまでの仕事が 1 行も無い人物は区分を照らさない
  - 添え書きの付いた人物の名義は、エンコーダが同じ名前の名義が 1 件だけでも `名前#alias_id` で書き出す（保存済みのクレジットを開き直して編集しても止まらない）
- 企業の `[屋号|画面の表記]` は、画面に出た企業名の表記揺れ。`[BUG FILMS|BUGFILMS]` のように書くと、屋号は `|` の左側で引き当て、右側を `credit_block_entries.company_display_text` に持つ。屋号と空白・中黒・記号の有無や位置だけが違うときに使い、字そのものが違うときは名義を足す。alias_id を明示するときは `[屋号#alias_id|画面の表記]`、誤記の `×` と併せるときは `[屋号|画面の表記]×誤記`（誤記は `]` の外）。COMPANY のエントリだけで使え、LOGO（`[屋号#CIバージョン]`）に付けると警告して読み捨てる
- 筆頭の会社の `[[屋号|画面の表記]]` も画面に出た会社名の表記揺れ。`[[スタジオ・トゥインクル|スタジオトゥインクル]]` のように書くと、屋号は `|` の左側で引き当て、右側を `credit_role_blocks.leading_company_display_text` に持つ。2 社の連名の 2 社目は `[[1 社目]]間の字[[2 社目|画面の表記]]` で `leading_company2_display_text` に持つ。逆翻訳も同じ形で書き出す
- 声の出演の役名の中の `\n`（バックスラッシュと n）は画面の改行。`<てんびん座の\nプリンセス>MAKO` のように書くと、名義は改行を抜いた「てんびん座のプリンセス」で引き当て、改行入りの役名を `credit_block_entries.character_display_text` に持つ。役名が画面で折れているときだけ使う
- 声の出演の役名の `名義|画面の役名` は、画面の役名が名義の頭を省いた後ろの部分だけのとき（双子の姓を省いた役名など）。`<菓彩みつき|みつき>宮田 俊哉` のように書くと、名義は `|` の左側で引き当て、右側を `credit_block_entries.character_display_text` に持つ。右側は名義の後ろの部分で、名義より短い字にする
- 行頭 `^{役名の形|声優の形} ` で、前の行と同じ役名・同じ声優が続く声の出演の行の画面の組み方（`same_character_layout` / `same_person_layout`）を入れる。形は `REPEAT`（毎行書く）・`TOP`（最初の行に 1 回だけ書き、以降の行は空き）・`MIDDLE`（縦の真ん中に 1 回だけ書く）のどれかで、片方は空でよく、`|` と後ろは省略可（`^{TOP} <生徒>山田 花子`、`^{|MIDDLE} <天宮いくと>依田 菜津`）。続くまとまりの 2 行目以降に書く
- `役職名: @label=文字` の役職ヘッダ（または役職開始行の直後の `@label=文字` 単独行）で、画面の役職の表記を入れる。役職名と表記（中黒・送り仮名・長音など）が違うときに書き（例: `CGプロダクションマネージャー: @label=CGプロダクション・マネージャー`）、クレジットではその表記で出す。役職名と同じ文字を書いたときは何も入れない。逆翻訳では役職ヘッダの次の行に `@label=文字` を出す
- 役職開始行の直後の `@misprint=文字` 単独行で、画面に出た役職名の誤記を入れる。役職ヘッダには正しい役職名を書き、画面の誤った文字をこの行に書く（例: `デジタル特殊効果:` の次の行に `@misprint=デジタル特種効果`）。クレジットでは誤記を取り消し線で出し、改行して正しい表記を出す。逆翻訳では役職ヘッダの次の行（`@label=` があればその次）に出す。誤記のある役職は `A+B: @join=文字` の形にまとめず、役職ごとに書く形で出す
- `A+B: @join=文字` の役職ヘッダで、画面で 1 行にまとめて出る役職（「キャラクターデザイン・作画監督」など）を入れる。役職 A・B を同じエントリを持つ別々の役職として作り（エントリは 1 回だけ書けばよい）、クレジットでは 1 行にまとめて出す。区切りは半角 `+` か全角 `＋` で、3 つ以上もまとめられる。まとめた行の文字は `@join=` の右側に画面どおりに書き、アプリが役職ごとの表記と区切りの文字（「・」「／」など）に分けて保存する
  - 画面の文字が役職名どおりなら、そのまま書く（`キャラクターデザイン+作画監督: @join=キャラクターデザイン・作画監督`）。文字を「役職名 + 区切り + 役職名 …」に分け、区切りに使えるのは文字・数字以外（「・」「／」「＆」・空白など）だけ。分けられないとき、分け方が一通りに決まらないとき（「作画監督」と「作画監督補」のように役職名がほかの役職名に含まれていて、並びが文字と食い違うときなど）は、黙って保存せず適用不可の警告になる
  - 画面の表記が役職名と違うときは、角括弧で役職の部分を示す（`@join=[キャラクター・デザイン]・[作画監督]`）。括弧の中が役職の表記、括弧の外が区切り。括弧は半角 `[ ]` と全角 `［ ］` のどちらでもよい。括弧の数が役職の数と合わないとき、括弧の中がまとめるほかの役職の名前そのもの（役職の並びと文字の並びが食い違っている）のときは適用不可の警告になる
  - 役職名が上下 2 段に重なって出る画面（区切りが改行）は、改行を `\n` と書く（`キャラクターデザイン+作画監督: @join=キャラクターデザイン\n作画監督`、`@join_previous=\n`）。保存される区切りは改行で、サイトのクレジットと Catalog のプレビューでは役職名の欄に 2 段で出す（区切りの改行を `<br>` にする）。逆翻訳でも区切りの改行は `\n` で書き出す
  - まとめた役職では強制新規（`*X` / `<*X>`）は使えない（役職の数だけ新規作成されてしまうため、適用不可の警告になる）
  - 役職ごとに書く形もある：先頭の役職は普通に書き（表記が違えば `@label=`）、後続の役職の役職開始行の直後に `@join_previous=区切り`（区切りが無ければ `@join_previous`）を書く。区切りの前後の空白も区切りに含めたいときは `@join_previous=[　]` のように角括弧で囲む。先頭の役職に `@join=文字` を書いて後続の役職に `@join_previous` を付ける形でもよく、`@label=` や `@join_previous=区切り` と文字が食い違うときは適用不可の警告になる
  - 役職開始行の直後に `@hide_label` を書くと、その行だけ役職名を出さない（`credit_card_roles.hide_role_label = 1`）。同じ見出しの下に 2 社目のスタッフが続く画面（「CG制作協力」の下に 2 社など）で、2 社目の見出しの役職に付けて見出しが 2 度出ないようにする
  - 役職開始行の直後に `@not_on_screen` を書くと、その行は画面にはクレジットされていないものとして持つ（`credit_card_roles.not_on_screen = 1`）。毎回出る役職がその回だけ画面から抜けているクレジット漏れのときに、データとしては入れて数えつつ、表示では括弧で包んで示す
  - 役職開始行の直後に `@label_not_on_screen` を書くと、その行の役職名だけが画面にはクレジットされていないものとして持つ（`credit_card_roles.role_label_not_on_screen = 1`）。名前は画面に出ているが役職の見出しが無いとき（ED の原画の末尾に 1 人だけで出ている人が、実質は「料理作監」の担当など）に、役職はデータとして入れて数えつつ、表示では役職名だけを括弧で包んで示す。`@not_on_screen` と同じ役職に両方は書けない（適用不可の警告になる）
  - 役職開始行の直後に `@theme_song_seq=N` / `@theme_song_seq=N-M` を書くと、その役職の行で主題歌のループが出す曲を、劇中順（`episode_theme_songs.seq` / `series_theme_songs.seq`）が N の曲、または N 以上 M 以下の曲だけにする（`credit_card_roles.theme_song_seq`）。主題歌のカードが 2 枚に分かれ、挿入歌がカードごとに分かれて出る回で、挿入歌の役職を両方のカードに置いてそれぞれに書く（例: 1 枚目の `挿入歌:` の次の行に `@theme_song_seq=2`、2 枚目に `@theme_song_seq=3-4`）。値は半角数字で、N-M は N ≦ M。形が違うときは適用不可の警告になる
  - 逆翻訳では、エントリ・所属表記レイアウトがそろっていて後続の役職に備考が無ければ `A+B: @join=文字` の形に戻し（表記がすべて役職名どおりで一通りに分け直せるときは角括弧なし、それ以外は角括弧あり）、そろわなければ役職ごとに書く形で出す
- `@roll` 単独行で当該カードをロール（流れるクレジット、`credit_cards.presentation='ROLL'`）にする。カード内のどこに書いてもよく、逆翻訳ではカード区切り直後に出す。1 つのクレジットの中でカード → ロール → カードと切り替わる映画の ED は、ロール部分を `@roll` のカード 1 枚で表す
- `@notes=値` で直近スコープ（Card/Tier/Group/Role/Block のうち最後に開いたもの）の `notes` を設定
- 修飾子は重ねがけ可（例: `🎬 & 山田 太郎 // 旧名義あり`）
- 250 ms デバウンスでパースしてプレビュー反映、Block 重大度の警告 1 件で「適用」ボタンが Disabled
- 適用時、未登録役職は `QuickAddRoleDialog` を 1 件ずつ起動して登録、Person / Character / Company は自動 QuickAdd、引き当てに失敗した名前は TEXT エントリ（`raw_text`）に降格
- LOGO エントリのみ屋号 + CI バージョン未ヒット時は TEXT 降格 + InfoMessage（マスタ管理画面の「ロゴ」タブで明示登録するよう促す）

**ラウンドトリップ性**: `CreditBulkInputEncoder` は Draft 階層を一括入力フォーマットに逆翻訳するため、「右クリック → 一括入力で編集 → 編集 → 適用」のサイクルで既存クレジットの大幅な書き換えがテキストエディタ感覚で行える。

**「旧名義 =&gt; 新名義」記法**: 人物・キャラ・企業屋号・LOGO の屋号部いずれの位置でも、`旧名義 =&gt; 新名義` の記法でリダイレクトを明示できる。矢印の向きは「名義が変わった」遷移方向に揃え、左 = 既存マスタの参照キー、右 = この行で実際に表示する別名義。

- 例: `青木 久美子 => 青木 久実子` — 左の「青木 久美子」を `person_aliases.name` 完全一致で引き当てて `person_id` を取得し、同 person 配下に右の「青木 久実子」を新 alias として登録
- 例: `[東映アニメ => 東映アニメーション]` — COMPANY エントリ
- 例: `<キュアブラック => 美墨なぎさ>本名 陽子` — VOICE_CAST 行。`<>` 内に `=>` でキャラの別名義を、外側の声優部にも独立して `=>` を書ける（両側併用可）
- 例: `[東映アニメ => 東映アニメーション#2024年版]` — LOGO エントリ。屋号部分（`#` の左側）のみ `=>` を解釈

旧名義が既存マスタに見つからない場合は警告 `InfoMessages` を出した上で、右側のみで通常の新規作成にフォールバック。

**似て非なる名義の警告 + 新規登録候補の事前通知**: 新規作成しようとしている名義について、`person_aliases` / `character_aliases` / `company_aliases` を全件取得し、空白除去後の LCS（最長共通部分列）／ max(len) ≥ 0.5 を満たすが完全一致でない既存名義があれば警告に積む。漢字違い（「五條 真由美」↔「五条真由美」）や空白違いの誤入力を検出。完全一致なし + 似て非なる候補もなしの「ピュアに新規登録される予定」の名義は、情報レベル（ℹ）の警告として「Apply 時に新規 person + alias を作成します」と表示する。`roles` マスタに無い役職表示名も同様に通知する。

**判定タイミング**: 入力テキストの 250 ms デバウンス後にリアルタイム判定。`CreditBulkApplyService.CheckSimilarNamesAsync` が呼ばれ、新規作成予定の名義について全件比較。結果は警告ペイン（`lstWarnings`）に他のパース警告と同じ並びで表示（行番号付き、`Severity = Warning` または `Info` なので Apply ボタンは無効化されない）。連続入力時は `CancellationTokenSource` で前の判定を取り消す。

**ダイアログレイアウト**: 右ペインのプレビュー（上）：警告（下）の比率は 4:1（8:2）（`splitterDistance` 515）。

#### Card / Tier / Group / Role の備考編集

ツリーで Card / Tier / Group / 役職ノードを選択すると、右ペインに `NodePropertiesEditorPanel` が表示され、対応する DB 列（`credit_cards.notes` / `credit_card_tiers.notes` / `credit_card_groups.notes` / `credit_card_roles.notes`）の備考を直接編集できる。複数行 TextBox + 「💾 保存」ボタンの単純な構成。

#### 名寄せ機能

`CreditMastersEditorForm` の人物名義 / 企業屋号 / キャラ名義タブそれぞれにボタンを 2 つずつ:

- **「別人物（企業／キャラ）に付け替え...」** (`AliasReassignDialog`): 選択中名義の紐付け先だけを別の既存親に変更する。親本体の表示名は変更しない
- **「この名義で改名...」** (`AliasRenameDialog`): 新表記を入力して改名する。人物・企業の場合は新 alias を作成して旧 alias と predecessor/successor で自動リンク、キャラの場合は現 alias を上書き（character_aliases に履歴列が無いため）

孤立した旧親（紐付く名義が 0 件になった `persons` / `companies` / `characters`）は付け替え時に自動で論理削除される。

---

### クレジット入力レシピ集（役職別のブロック構成）

クレジットは「役職 → ブロック → エントリ」の 3 階層構造を取り、役職に紐づく `default_format_template`（DSL テンプレート）が「どのブロックから何のエントリを取り出してどう並べるか」を決める。

> **💡 補足**: 長尺クレジットは「📝 クレジット一括入力...」でテキスト形式投入、既存も「📝 一括入力で編集...」から逆翻訳して書き換え可能。本節のレシピは最終的に作りたい構造を理解するためのリファレンス。

#### 連載（`SERIALIZED_IN`） + 漫画（`MANGA`）

**役職構成**: 連載クレジットでは、雑誌等の連載媒体を表す `SERIALIZED_IN` と、漫画家を表す `MANGA` の 2 役職に分割する（同居させると `CreditInvolvementIndex` の集計で漫画家が「連載」役職として誤集計されるため）:

- `SERIALIZED_IN`「連載」: 雑誌（COMPANY エントリ）のみ
- `MANGA`「漫画」: 漫画家（PERSON エントリ）のみ

表示上は `SERIALIZED_IN` テンプレの中で兄弟役職参照構文 `{ROLE:MANGA.PERSONS}` を使い、同 Group 内の MANGA 役職下の人物を取り込む。テンプレ内の漫画役職ラベルはプレースホルダ `{ROLE_LINK:code=MANGA}` で、役職詳細ページ `/creators/roles/manga/` への太字リンク。

**テンプレ（`SERIALIZED_IN`）**:
```
{#BLOCKS:first}{LEADING_COMPANY}「{COMPANIES:wrap=""}」
{ROLE_LINK:code=MANGA}・{ROLE:MANGA.PERSONS}{/BLOCKS:first}{#BLOCKS:rest}
　「{COMPANIES:wrap=""}」{/BLOCKS:rest}ほか
```

**テンプレ（`MANGA`）**: `{PERSONS}` のみ（普段は `{ROLE:MANGA.PERSONS}` 経由で間接評価）

**期待する展開結果**:
```
連載 講談社「なかよし」
     漫画・上北 ふたご
     「たのしい幼稚園」
     「おともだち」ほか
```

**期待する HTML 出力**:
```html
<a href="/companies/6/">講談社</a>「<a href="/companies/6/">なかよし</a>」
<strong><a href="/creators/roles/manga/">漫画</a></strong>・<a href="/people/%E4%B8%8A%E5%8C%97%E3%81%B5%E3%81%9F%E3%81%94/">上北 ふたご</a>
　「<a href="/companies/6/">たのしい幼稚園</a>」
　「<a href="/companies/6/">おともだち</a>」ほか
```

**ブロック構成**:
```
Card / Tier / Group
├─ Role: SERIALIZED_IN 連載 (order_in_group=1)
│   ├─ Block #1 (1 cols, 1 entries) ← {#BLOCKS:first}
│   │   leading_company_alias_id = 「講談社」屋号 ID
│   │   └─ [COMPANY] #1 「なかよし」屋号
│   ├─ Block #2 (1 cols, 1 entries) ← {#BLOCKS:rest} の最初
│   │   └─ [COMPANY] #1 「たのしい幼稚園」屋号
│   └─ Block #3 (1 cols, 1 entries) ← {#BLOCKS:rest} の続き
│       └─ [COMPANY] #1 「おともだち」屋号
└─ Role: MANGA 漫画 (order_in_group=2)
    └─ Block #1 (1 cols, 1 entries)
        └─ [PERSON] #1 「上北 ふたご」名義
```

**ポイント**:
- 著作権表記・映画のタイトルカードのような「表記のみ」の役職は `role_format_kind = 'NOTICE'` にする。クレジットに表示はするが、並ぶ企業・人物の関与（クレジット履歴・担当数・役職ラベル）には数えず、役職詳細ページ（`/creators/roles/{code}/`）も作らない。役職名もリンクにしない
- 著作権表記のカードは役職 `COPYRIGHT`（役職名は画面に出さない）で表す。1 ブロックに © 表記の TEXT エントリと権利者の COMPANY エントリを並べ、既定テンプレ `{#BLOCKS}{TEXTS}{?COMPANIES}\n{COMPANIES:sep="/",wrap=""}{/?COMPANIES}{/BLOCKS}` で「© 表記」「会社/会社/…」の 2 行に出す
- 画面に出る一般のお子さんの名前（デザインの応募作の作者など）は人物を作らず、役職 `ON_SCREEN_TEXT`（画面の文字）の TEXT エントリで持つ。既定テンプレ `{#BLOCKS:first}<strong>{TEXTS}</strong>{/BLOCKS:first}{#BLOCKS:rest}\n{TEXTS}{/BLOCKS:rest}` で、1 ブロック目（「カップケーキ デザイン」など）を太字、2 ブロック目以降（「奥野 奈々花ちゃん」など）を普通の字で出す。TEXT エントリの末尾の敬称「ちゃん」「くん」は、画面どおり名前より小さく（80%）組む（`TextEntryHtml`、サイトのクレジットと Catalog のプレビューで共通）
- 映画のタイトルカード（作品タイトルと映倫審査番号だけのカード）は、カードの位置を示す役職 `TITLE`（エントリを持たず、役職名は画面に出さない）で表す。中身はシリーズマスタから引き、既定テンプレ `<span class="film-title-card"><strong>『{SERIES_TITLE}』</strong><span class="film-title-marks">{?CJ_MARK}<span class="cj-mark" title="CJマーク">{CJ_MARK}</span>{/?CJ_MARK}{?FILM_RATING_NO}<span class="film-rating">(映倫 {FILM_RATING_NO})</span>{/?FILM_RATING_NO}</span></span>` で `series.title`（太字・二重鉤括弧）を出し、その下に、タイトルと同じ幅の箱の右寄せで CJ マークの印（`series.film_cj_mark` が立っている作品だけ、丸囲みの「CJ」）と `series.film_rating_no`（「(映倫 番号)」）を並べる（CJ マークが映倫審査番号のすぐ左）。画面で CJ マークが左下・映倫審査番号が右下に分かれる作品は、作品専用のテンプレで `film-title-marks` に `marks-split` を足す。CJ マークが最後の画面に出る作品は、作品専用の著作権（`COPYRIGHT`）のテンプレで © の行の左・右・上の行に置き、© の上の行の右端に寄せるときは `<span class="film-end-card"><span class="film-end-marks">（CJ マーク）</span><span class="film-end-text">（© の行）</span></span>` で包む（`{SERIES_TITLE}` / `{FILM_RATING_NO}` は SERIES スコープのクレジットでだけ値を持ち、EPISODE スコープでは空）
- `{ROLE_LINK:code=MANGA}` は役職コードから役職詳細ページへのリンク化済み HTML を太字付きで埋め込むプレースホルダ。SiteBuilder 側は `<strong><a href="/creators/roles/manga/">漫画</a></strong>`、Catalog 側プレビューは `<strong>漫画</strong>`（リンクなし）を出力。`<strong>` ラップはレンダラ側で一律付与
- `{ROLE:MANGA.PERSONS}` は兄弟役職参照の構文。同 Group 内で `role_code='MANGA'` の役職を 1 つ探し、その役職配下の Block 群を一巡りして `{PERSONS}` を Block ごとに評価
- `{ROLE:CODE.PLACEHOLDER}` の 1 段ネスト不可（無限ループ防止）
- 雑誌名（「なかよし」など）は雑誌ごとの団体（`companies`）の屋号として登録し（誌名と「〜編集部」を同じ団体の屋号に持つ）、出版社とは `company_relations`（`PARENT`）でつなぐ
- `{COMPANIES:wrap=""}` の wrap オプションは `「」` の括弧文字
- 漫画家共著の場合は `MANGA` 役職下の Block 内に PERSON エントリを 2 件並べる

#### オープニング主題歌（`THEME_SONG_OP`）/ エンディング主題歌（`THEME_SONG_ED`）

**テンプレ（OP）**:
```
{ROLE_NAME}
{THEME_SONGS:kind=OP}
```

**期待する展開結果（OP の例）**:
```
オープニング主題歌
「DANZEN! ふたりはプリキュア」
作詞:青木久美子
作曲:小杉保夫
編曲:佐藤直紀
うた:五條真由美

マーベラスエンターテイメント
```

**ブロック構成**:
```
Role: THEME_SONG_OP オープニング主題歌 (order 1)
├─ 📀 Song(OP): ... ← episode_theme_songs から動的取得（仮想ノード、編集不可）
└─ Block #1 (1 cols, 1 entries) ← レーベル表記用のブロック
    └─ [COMPANY] #1 「マーベラスエンターテイメント」屋号
```

**ポイント**:
- 楽曲は `episode_theme_songs` テーブルが真実の源泉。ツリー上は読み取り専用の楽曲仮想ノードとして自動表示
- レーベル名（販売元）はクレジット表記される文字列なので、ブロックの `[COMPANY]` エントリで明示的に持つ

#### 主題歌（黎明期 OP+ED 統合）（`THEME_SONG_OP_COMBINED`）

**テンプレ**:
```
{ROLE_NAME}
{THEME_SONGS:kind=OP+ED,columns=2}
```

**ブロック構成**:
```
Role: THEME_SONG_OP_COMBINED 主題歌 (order 1) [横 2 カラム表示指定]
├─ 📀 Song(OP): 『DANZEN! ふたりはプリキュア』 ...
├─ 📀 Song(ED): 『ゲッチュウ! らぶらぶぅ?!』 ...
└─ Block #1 (1 cols, 1 entries)
    └─ [COMPANY] #1 「マーベラスエンターテイメント」屋号
```

OP 曲と ED 曲が「主題歌」という 1 枠の中に 2 カラム横並びで並ぶ表現。ED カードには別途主題歌役職を置かない（黎明期は OP 1 枠だけが主題歌枠）。

#### 挿入歌（`INSERT_SONG`）

**テンプレ**:
```
{ROLE_NAME}
{THEME_SONGS:kind=INSERT}
```

**ブロック構成**:
```
Role: INSERT_SONG 挿入歌 (order 1)
├─ 📀 Song(INSERT): ... ← 1 曲または複数曲
└─ Block #1 (1 cols, 1 entries)
    └─ [COMPANY] #1 レーベル屋号
```

複数曲ある場合は `episode_theme_songs.insert_seq` の昇順で縦並びで全部出る。

#### 挿入歌（ノンクレジット）（`INSERT_SONGS_NONCREDITED`）

**テンプレ**:
```
{ROLE_NAME}
{THEME_SONGS:kind=INSERT}
```

実放送ではクレジットされなかったが楽曲事実としてデータベースに保持しておきたい挿入歌枠。役職コード上は `INSERT_SONG` と同じ `kind=INSERT` を引くが、運用上はどちらか一方だけ置く前提。楽曲ノードラベルに `🚫[ノンクレジット]` マークが付与される。

#### 通常役職（`PRODUCER` / `ORIGINAL` / `MUSIC` 等の人物 1 〜複数列挙）

**テンプレ（既定）**:
```
{ROLE_NAME}
{#BLOCKS}{PERSONS}{/BLOCKS}
```

**ブロック構成**:
```
Role: PRODUCER プロデューサー (order 1)
└─ Block #1 (1 cols, 1 entries)
    ├─ [PERSON] #1 「西澤萌黄」名義（所属:ABC）
    ├─ [PERSON] #2 「高橋知子」名義（所属:ADK）
    └─ [PERSON] #3 「鷲尾天」名義
```

1 ブロックに人物名義をすべて並べるシンプルな形式。`{PERSONS}` プレースホルダの既定 `sep="、"` で読点区切り。

#### キャラクター × 声優（`VOICE_CAST`）

**ブロック構成**:
```
Role: VOICE_CAST 声の出演 (order 1)
└─ Block #1 (m×n)
    ├─ [CHARACTER_VOICE] #1 キャラ「美墨なぎさ」 / 声優「本名陽子」
    ├─ [CHARACTER_VOICE] #2 キャラ「雪城ほのか」 / 声優「ゆかな」
    └─ ...
```

`[CHARACTER_VOICE]` エントリは「キャラクター名義（`character_aliases`）+ 声優名義（`person_aliases`）」のペアで 1 行を成す。`character_alias_id` の代わりに `raw_character_text`（モブ等のマスタ未登録）も使える。

声優を伏せて「謎の少女　？」のようにクレジットされた行は、声優名義を本来の人物に紐付けたうえで、画面の表記を `person_masked_text` に入れる。サイトと Catalog のプレビューでは「？ (仙台 エリ)」のように、伏せ字の後ろに正名義を括弧で添えて出す（正名義は人物詳細へのリンク）。出演回数などの集計は通常どおり数える。Catalog の一括入力の記法にはこの列を持たないので、一括入力で書き直すと伏せ字は消える。

#### 制作協力 / 制作（ロゴ列挙系）

**ブロック構成**:
```
Role: PRODUCTION_COOPERATION 制作協力 (order 1)
└─ Block #1 (1 cols, 1 entries)
    └─ [LOGO] #1 「東映」マーク+横書きゴシック

Role: PRODUCTION 制作 (order 2)
└─ Block #1 (1 cols, 1 entries)
    ├─ [LOGO] #1 「ABC」ABC(1989年3代目ロゴ)
    ├─ [LOGO] #2 「ADK」ADK(2002年ロゴ)
    └─ [LOGO] #3 「東映アニメーション」東映アニメーション(通常ロゴ)
```

`[LOGO]` エントリはロゴ画像と CI バージョン（時期）を持つ。同じ会社でもロゴが時期によって違うため、バージョン別管理。

ロゴは、そのロゴに書かれている文字の屋号（`company_aliases`）にぶら下げる（MAGNET by SHIBUYA109 のロゴは SHIBUYA109エンタテイメントの屋号「MAGNET by SHIBUYA109」の下）。サイトのクレジットと Catalog のプレビューは、ロゴのエントリを親の屋号の名前で出し、CI バージョンは出さない。文字の無いロゴは、ロゴを表す屋号（東映アニメーションの「プリキュア15周年」）にぶら下げ、クレジットでの表記（`display_text_override`）に「(プリキュア15周年ロゴ)」のような字を入れる。

#### 共通の運用ルール

- **`leading_company_alias_id`** はブロック先頭に企業屋号を出すケースの特殊フィールド。連載や特殊な役職でのみ使う
- ブロックの途中に TOEI ANIMATION PHILS.（Toei Phils.・TAP）の屋号エントリがあるとき、その後ろ（次の屋号・ロゴの手前まで）に続く漢字を含まない名前（現地スタッフのカタカナ・ローマ字の名前）は、集計（`CreditInvolvementIndex`）で TAP を筆頭にしたブロックの配下と同じく TAP のメンバーとして数える。クレジットの体裁は変えない
- **`leading_text`**（`credit_role_blocks`）は、会社・団体のデータを作らない文字だけの筆頭の団体（画面の表記どおり）。サイトのクレジットと Catalog のプレビューは筆頭の会社と同じ位置に文字だけで出し、下の名前を全角 1 字ぶん字下げする。リンクは付けず、所属・集計にも数えない。筆頭の会社（`leading_company_alias_id`）と両方あるときは会社を出す。Catalog のツリーではブロックのラベルに「先頭=「…」[文字]」と出る
- **`leading_company2_alias_id`** / **`leading_company_separator`** / **`leading_company_suffix`**（`credit_role_blocks`）は、筆頭の 2 社目の会社名義・2 社の間の字・筆頭の会社名の後ろに付く字（どれも画面の表記どおり）。「スタジオトゥインクル/AMGA 撮影班」なら 1 社目がスタジオトゥインクル、2 社目が AMGA、間の字が「/」、後ろの字が「 撮影班」。サイトのクレジットと Catalog のプレビューは筆頭の行に「社名1 + 間の字 + 社名2 + 後ろの字」を 1 行で出し、社名はそれぞれ企業詳細へのリンクにする（間の字・後ろの字は文字だけ）。役職テンプレートの `{LEADING_COMPANY}` も同じ形。後ろの字は 1 社だけのときも使える。2 社目も 1 社目と同じく屋号関与と、配下の人物のメンバーとしての関わりに数え（`CreditInvolvementIndex`）、Catalog の候補メニューの「屋号の所属」（`RoleAliasUsageRepository`）にも 2 社目のブロックを含める。`leading_company_not_on_screen` の括弧は筆頭の行全体を包む。Catalog のツリーではブロックのラベルに「先頭=「1 社目」＋「2 社目」 間=「…」 後ろ=「…」」と出る
- **`leading_company_not_on_screen`**（`credit_role_blocks`）は、役職と人の名前は画面に出ているのに筆頭の会社だけがその回の画面から抜けているクレジット漏れの印。会社はデータとして入れて所属・集計に数え、サイトのクレジットと Catalog のプレビューは「（三晃プロダクション）」と括弧で包んで薄い色で出す（`.leading-not-on-screen`）。一括入力は `[[屋号]]` の行のすぐ後に `@leading_not_on_screen` と書く
- **`continues_previous`**（`credit_role_blocks`）は、そのブロックが前のブロックの続きである印。列数（`col_count`）はブロックごとに 1 つなので、画面では空行なしで続くのに途中の行だけ升の数が違うクレジット（1 つの升に 2 人が詰まって 5 人並ぶ行など）は、その行を別のブロックにしてこの印を付ける。サイトのクレジットと Catalog のプレビューはブロックの間の空き（`block-break`）を入れずに前の行へ続け、クレジット編集のツリーはブロックに「[続き]」を添える。一括入力は `@continues_previous`、生成プログラムは `B(..., cont=1)`。役職の最初のブロックに付いたものはヘルスチェックの D5 で拾う
- **`person_display_text`**（`credit_block_entries`）は、画面に出た人物名の表記揺れを持つ欄。既存の名義と空白・中黒・記号の有無や位置だけが違う表記（「ロメオ・アンニョンヌエボJr.」に対する「ロメオ・アンニョンヌエボ Jr.」など）を、名義を増やさずにエントリごとに持つ。名義（`person_alias_id`）は既存の名義につないだまま、サイトのクレジットと Catalog のプレビューは名義の名前の代わりにこの字を出す（リンク先は名義の人物のまま。誤記ではないので取り消し線などの印は付けない）。クレジットの表の外（人物のページの一覧など）では名義の名前のまま出す。PERSON・CHARACTER_VOICE のエントリにだけ付ける。一括入力は `名義|画面の表記`、生成プログラムは `'名義|画面の表記'`。空白・記号を除いた字が名義と違うもの・名義と同じ字のものはヘルスチェックの D7 で拾う
- **`company_display_text`**（`credit_block_entries`）は、画面に出た企業名の表記揺れを持つ欄。`person_display_text` と同じ扱いで、既存の名義と空白・中黒・記号の有無や位置だけが違う表記（公式の名乗りの名義「BUG FILMS」に対する画面の「BUGFILMS」など）を、名義を増やさずにエントリごとに持つ。名義（`company_alias_id`）は既存の名義につないだまま、サイトのクレジットと Catalog のプレビューは屋号の名前の代わりにこの字を出す（リンク先は名義の会社のまま。誤記ではないので印は付けない）。クレジットの表の外（会社のページの一覧など）では名義の名前のまま出す。COMPANY のエントリにだけ付ける。一括入力は `[屋号|画面の表記]`、生成プログラムは `'CO:名義|画面の表記'`（空白・記号を除いた字が名義と違うもの・名義と同じ字のものは止まる）。役職テンプレートの `{COMPANIES}` もこの字を出す
- **`leading_company_display_text`** / **`leading_company2_display_text`**（`credit_role_blocks`）は、ブロックの筆頭の 1 社目・2 社目の、画面に出た会社名の表記揺れを持つ欄。`company_display_text` と同じく、名義と空白・中黒・記号の有無や位置だけが違う表記（名義「スタジオ・トゥインクル」に対する画面の「スタジオトゥインクル」など）を、名義を増やさずにブロックごとに持つ。NULL なら名義の名前で出す。サイトのクレジット・Catalog のプレビュー・役職テンプレートの `{LEADING_COMPANY}`・各話のスタッフの札の所属は、名義の名前の代わりにこの字を出す（リンク先と集計は名義の会社のまま）。一括入力は `[[屋号|画面の表記]]`
- **`character_display_text`**（`credit_block_entries`）は、声の出演の役名を画面の組みどおりに持つ欄。1 つの役名が画面で 2 行以上に折れて出るとき（「てんびん座の」「プリンセス」など）、キャラは 1 つのまま、画面の役名を改行（LF）ごと入れる。サイトのクレジットと Catalog のプレビューは名義の名前の代わりにこの字を改行の位置で折って描き（キャラのページへのリンクは 1 つのまま）、クレジットの表の外（人物・キャラのページの一覧など）では名義の名前のまま出す。改行を抜いた字はキャラの名義と同じにする。画面の役名が名義の頭を省いた後ろの部分だけのとき（双子の姓を省いた「みつき」＝名義「菓彩みつき」など）も、名義はフルネームのまま、画面の字をこの欄に入れる（名義の後ろの部分で名義より短い字。判定は `CreditBlockEntry.IsValidCharacterDisplayText`）。一括入力は役名の中の `\n`（折れているとき）と `<名義|画面の役名>`（頭を省いたとき）、生成プログラムは `'<キャラ|画面の役名>声優'`。名義と食い違うものはヘルスチェックの D6 で拾う
- **`same_character_layout` / `same_person_layout`**（`credit_block_entries`）は、声の出演で前の行と同じ役名・同じ声優が続くときの画面の組み方。同じブロックで直前の声の出演と役名（または声優）が同じ行に、`REPEAT`（毎行書く）・`TOP`（まとまりの最初の行に 1 回だけ書き、以降の行は空き）・`MIDDLE`（まとまりの縦の真ん中に 1 回だけ書く）を入れ、まとまりの最初の行と前の行と続かない行は NULL。サイトのクレジットと Catalog のプレビューはこの値だけで描き分け、文字が同じかどうかでは決めない（値の無い行は毎行書く）。声の出演のエントリにだけ付ける（CHECK 制約 `ck_entry_same_layout_voice`）。付け忘れ・付け違いはヘルスチェックの D8 で見張る
- **`heading_series_id` / `heading_text`** はブロック先頭に見出しを出すフィールド。複数の作品のキャラクターが並ぶ映画の声の出演で、作品ごとのまとまりの頭に出る作品名（`heading_series_id` で作品を指し、画面の表記が正式タイトルと違えば `heading_text` に画面どおりの文字）や、「特別出演」のような作品ではない見出し（`heading_text` だけ）を表す。見出しは屋号よりも上に出る。見出しの文字が区切りの記号だけ（「＊」「●」など、文字・数字を含まない）のときは、名前のまとまりのあいだに画面で中央に置かれた区切りとして扱い、サイトのクレジットと Catalog のプレビューは見出しのセルに `block-heading-mark` を付けて中央にそろえる（声の出演ではキャラ名と声優名の 2 列ぶんの中央。判定は `CreditRoleBlock.IsMarkHeading`）
- **`position_v` / `position_h`**（`credit_card_tiers`）は、ティアの画面の上での位置。縦は `T`（上）/ `M`（中）/ `B`（下）、横は `L`（左）/ `C`（中央）/ `R`（右）で、NULL は未確認。ティアは 1 枚のカードの中で横位置の違うまとまり（左の列・右の列・下の中央など）で、`tier_no` は並び順だけを表すため、画面のどこにあったかを情報として持つ。サイトのクレジットと Catalog のプレビューは今までどおりティアを縦に積んで出し、位置は表示に使わない。ツリーのティアのノードには `[位置: TL]` を添える
- **エピソード別の役職テンプレ**（`role_templates.episode_id`）：同じシリーズの中で、回によって画面の書式（項目の見出しなど）が違うときに、その回だけのテンプレを持つ（Go!プリンセスプリキュアの挿入歌は #39・#45 が「歌唱：」、#27 が「歌：」）。`series_id` にはそのエピソードのシリーズを入れる。テンプレは (role_code, episode_id) → (role_code, series_id) → (role_code, NULL) の順に探す（サイトの `RoleTemplateResolver`、Catalog の `RoleTemplatesRepository.ResolveAsync`）。エピソード単位のクレジットでだけ効く。Catalog の「役職テンプレート」タブの「話数（0=全話）」に話数を入れて保存すると、そのシリーズのその話のテンプレになる
- **`role_label_text`**（`credit_card_roles`）は、画面の役職の表記。役職マスタの名前（`roles.name_ja`）と表記（中黒・送り仮名・長音など）が違うときだけ入れ、NULL なら役職名で出す。役職はクレジットの画面の名前どおりに作るのが原則で、同じ役職の表記だけの揺れ（「CGプロダクションマネージャー」と「CGプロダクション・マネージャー」など）を、役職を分けずにクレジットごとに持つためのフィールド。語が違う・頭に語が付く役職（「CGテクニカルディレクター」と「テクニカルディレクター」など）は別の役職として作る。サイトのクレジット（`CreditTreeRenderer`）と Catalog のプレビュー（`CreditPreviewRenderer`）は、役職名のセル・テンプレの `{ROLE_NAME}`・シリーズ別の見出し上書き（`role_templates.content_header_override`）・絵コンテと演出をまとめた行の役職名・声の出演の末尾に足す「協力」行（`CASTING_COOPERATION` の画面の表記。TV の画面では「協力」）をこの表記で出す（サイトではリンク先は役職の詳細ページのまま）。表記の改行は、画面で見出しが 2 行に積まれている所（「エンディングダンス」の下に「CGディレクター」など）で、役職名のセルでは `<br>` で行を分けて描く。`hide_role_name_in_credit` の役職は表記があっても役職名を出さない。人物ページ・役職ページ・シリーズ一覧・統計などの集計と表示は役職マスタの名前のまま。表記の決め方は `CreditRoleLabel`（SiteBuilder・Catalog 共通）。入っている表記の一覧は `db/health_check/role_label_text_list.sql` で出せる
- **`title_misprint_text`**（`episode_theme_songs` / `series_theme_songs`）は、クレジットの画面に出た曲名の誤記（Yes!プリキュア5 の ED「キラキラしちゃって My True Love!」が「きらきらしちゃって MY True Love!」と出たなど。画面の曲名を丸ごと、文字もそのまま）。クレジットの主題歌の行（役職テンプレの `{SONG_TITLE}` と `{THEME_SONGS}` 既定の曲のまとまり）でだけ、誤記を取り消し線（`<del title="クレジット時の誤記">`）で出してから正しい曲名（`songs.title`）を続ける。話のページの主題歌・挿入歌の一覧や曲のページはクレジットの再現ではないので、正しい曲名だけを出す。Catalog の主題歌のコピー（他話から・範囲）と並べ替えは誤記ごと写し、入力欄の無い単発の保存（`UpsertAsync`）では誤記を渡さなければ今の誤記を残す
- **`title_credited_text`**（`episode_theme_songs` / `series_theme_songs`）は、クレジットの画面に出た曲名の表記（誤記ではない表記違い。曲名「IGNITION」が画面では「Ignition」など）。入っていれば、クレジットの主題歌の行（役職テンプレの `{SONG_TITLE}` と `{THEME_SONGS}` 既定の曲のまとまり）でだけ曲名の文字をこの表記で出す（打ち消し線は付けず、リンク先は曲の詳細ページのまま）。`title_misprint_text` と両方あるときは誤記を優先し、取り消し線の後ろには正しい曲名（`songs.title`）を出す。話のページの主題歌・挿入歌の一覧や曲のページは曲名のまま。Catalog に入力欄は無く SQL で入れる。主題歌のコピー（他話から・範囲）と並べ替えは表記ごと写し、単発の保存（`UpsertAsync`）では表記を渡さなければ今の表記を残す
- **`is_instrumental`**（`episode_theme_songs` / `series_theme_songs`）は、その回（その映画）ではインストゥルメンタルで使った印（既定 0）。紐付ける録音は元の歌の録音のままで、作詞・作曲・編曲・歌はその録音から出す。クレジットでは役職テンプレの `{?INSTRUMENTAL}` で書き分け、テンプレの無い既定の曲のまとまりと話のページの主題歌・挿入歌の一覧では曲名の後ろ（カギ括弧の内側）に「（インストゥルメンタル）」を添える。Catalog の主題歌のコピー（他話から・範囲）と並べ替えは印ごと写し、入力欄の無い単発の保存（`UpsertAsync`）では印を渡さなければ今の印を残す
- **`song_size_variant_code`**（`episode_theme_songs`）は、その回で流れたサイズ（`song_size_variants` への FK、NULL なら指定なし）。トロピカル〜ジュ！プリキュアの ED のように、同じ録音が TV サイズ Type.I〜V のようなサイズ違いで盤に入っていて、回ごとに流れたサイズが違うときに持つ。話のページとシリーズのページの主題歌・挿入歌の一覧では、曲名のカギ括弧の後ろに「TVサイズ Type.I」のようにサイズの名前（`song_size_variants.name_ja`）を、楽曲詳細のサイズと同じ緑のピル（`.recording-tracks-kind-badge.recording-tracks-kind-size`）で添える（NULL なら何も出さない。シリーズのページは、その系列で使った違うサイズを使った順に並べる）。再生ボタンはサイズごとに 1 つ、使った順に並べ、そのサイズの配信音源があればそれを鳴らす（無ければ録音ごとに選んだ音源。`ThemeArtTrackIndex.Resolve` / `ThemeSongCardParts.ResolvePlay`。鳴らす音源が同じボタンは 1 つにまとめる）。クレジットのカード（役職テンプレの描画）は画面の表記どおりなので使わない。Catalog の「エピソード主題歌」タブの「サイズ」で選び（先頭の「（指定なし）」が NULL。`_ANY` と次回予告は候補に出さない）、主題歌のコピー（他話から・範囲）と並べ替えはサイズごと写す
- **`song_size_variant_code`**（`series_theme_songs`）は、その作品で流れたサイズ（`song_size_variants` への FK、NULL なら指定なし）。映画などの作品のページの主題歌・挿入歌の一覧で、流れたサイズの名前を上と同じ緑のピルで添え、そのサイズの配信音源があればそれを鳴らす再生ボタンを並べる。NULL の行は録音ごとに選んだ音源のボタンを 1 つ出し、その音源のサイズを破線のピル（`.ts-size-unaired`。流れたサイズとは限らない音源）で添える。同じ録音を 2 つのサイズで使った作品（オープニング主題歌は TVサイズ、挿入歌は映画サイズ など）は、区分ごとに行を分けてそれぞれのサイズを入れる。入力欄は無く SQL で入れる（その作品のサウンドトラックなどの盤のトラックのサイズ表記から）
- **`episode_uses`** は、話のパートごとの使用曲（歌・劇伴など）の記録。`part_offset_ms` はパートの頭から使用が始まるまでの位置、`duration_ms` は使用尺で、どちらもミリ秒（分からなければ NULL。`duration_seconds` は秒の値）。`is_listed` は一覧に載せる行かの印で、OP・ED・予告などのパートの行は、記録しておいて、載せるかを行ごとに選ぶ（既定は 1）。サイトが読むのは、`episodes.is_uses_published = 1` の回の、`is_listed = 1` の行だけ（`SiteDataLoader`）。
- **`episode_theme_song_singers`** は、エピソードのクレジットの主題歌のカードに出た歌唱者。使った録音の歌唱者（`song_recording_singers`）と画面の歌唱者が違うとき（HUGっと！プリキュア #31 の挿入歌「キミとともだち」で、録音の 2 人ではなく 4 人の名前が出たなど）に、画面に出た歌唱者を名義でつないで持つ。列は `song_recording_singers` と同じ（`role_code`・`singer_seq`・`billing_kind`・名義の各列・`preceding_separator`・`affiliation_text`・`cv_label`・`notes`、種別ごとの必須列は同じ CHECK 制約）で、`episode_theme_songs` の 1 行（`episode_id`, `is_broadcast_only`, `theme_kind`, `seq`）に連なる（複合 FK、ON DELETE CASCADE / ON UPDATE CASCADE）。行がある主題歌は、クレジットのカード（役職テンプレの `{SINGER}` / `{CHORUS}`）の歌・コーラスとも録音の歌唱者ではなくこの表の行で描く（行の無い役職は出さない）。話のページの主題歌・挿入歌の一覧、曲のページ、歌唱の集計は録音の歌唱者のまま。Catalog に入力欄は無く SQL で入れる。声優名が「キャラ(CV:？？？)」のように伏せて出たときは、声優の名義は正体の人につないだまま、画面の字を `voice_masked_text` に持つ。クレジットのカードでは、クレジットの名前の伏せ字と同じく「？？？ (正名義)」の形で出す（正名義は薄い色の括弧、伏せ字にマウスを当てると「クレジットでは伏せられた表記」）
- **`role_misprint_text`**（`credit_card_roles`）は、画面に出た役職名の誤記（「デジタル特殊効果」が「デジタル特種効果」と出たなど）。サイトのクレジットと Catalog のプレビューは、役職名の欄（とシリーズ別の見出し上書き）の前に誤記を取り消し線（`<del title="クレジット時の誤記">`）で置き、改行して正しい表記（`role_label_text` か役職名）を出す。役職名の欄は幅が狭いので、名前の誤記のように横に並べず正誤で改行する。1 行にまとめた役職は、画面どおりの行（誤記の役職は誤記で）を取り消し線で 1 行目、正しい行を 2 行目に出す。集計は役職のまま。ツリーの役職ノードには `[誤記: 文字]` を添える
- **`join_previous` / `join_separator`**（`credit_card_roles`）は、画面で 1 行にまとめて出る役職（「キャラクターデザイン・作画監督　青山 充」など）の表示用フィールド。データは役職ごとに分けて同じエントリを入れ、2 つ目以降の役職に `join_previous = 1` と、直前の役職との区切りの文字 `join_separator`（「・」「／」など画面どおり、区切りが無ければ NULL）を持たせる。サイトのクレジットと Catalog のプレビューは、同じグループで役職の直後に続く `join_previous` の役職を 1 行にまとめ、各役職の表記（`role_label_text` か役職名）を区切りでつないだ文字を役職名として出す。サイトでは各役職の表記の部分を、その役職の詳細ページへのリンクにする（役職ごとの文字の範囲はデータで決まっているので、文字列を探して当てはめることはしない）。まとめる役職どうしでエントリ（ブロックの区切り・並び・参照先・表記）が一致しないときは、打ち間違いを隠さないよう別々の行で出し、SiteBuilder はビルド警告、プレビューは注記を出す（判定は `RoleJoinComparer`）。人物ページ・シリーズ一覧・統計などの集計は役職ごとに分かれたまま数える。ツリーの役職ノードには `[表記: 文字]` / `[直前の役職とまとめる 区切り「文字」]` を添える
- **`hide_role_label`**（`credit_card_roles`）は、その行だけ役職名を出さない印。1 のときサイトのクレジットと Catalog のプレビューは役職名の欄を空にして中身（会社・人物）だけを出す。データ（`role_code`）はそのままなので、関与・集計は変わらない。ツリーの役職ノードには `[役職名を出さない]` を添える
- **`not_on_screen`**（`credit_card_roles`）は、その行が画面にはクレジットされていない印（毎回出る役職がその回だけ抜けているクレジット漏れ）。データはそのまま持つので、関与・集計は変わらない。1 のときサイトのクレジットと Catalog のプレビューは役職名から中身までを「（協力　東映東京撮影所）」のように括弧で包み、薄い色で出す（マウスを載せると「画面にはクレジットされていない」）。声の出演の表の末尾に足す「協力」行も、協力の役職のいずれかに印があれば同じく括弧で示す。ツリーの役職ノードには `[画面に無い]` を添える
- **`role_label_not_on_screen`**（`credit_card_roles`）は、その行の役職名（見出し）だけが画面にはクレジットされていない印。名前・中身は画面に出ているが役職の見出しが無いとき（ED の原画の末尾に 1 人だけで出ている人が、実質は「料理作監」の担当など）に立てる。データはそのまま持つので、関与・集計は変わらない。1 のときサイトのクレジットと Catalog のプレビューは、役職名の欄（とシリーズ別の見出し上書き・テンプレの `{ROLE_NAME}`・自分の役職を指す `{ROLE_LINK}`）だけを「（料理作監）」のように全角の括弧で包み、`not_on_screen` と同じ薄い色で出す（マウスを載せると「画面にはクレジットされていない役職名」）。名前・中身はふつうに出す。1 行にまとめた役職は、印のある役職の表記だけを包む。声の出演の表の末尾に足す「協力」行は、協力の役職のいずれかに印があれば「協力」の文字だけを包む。`not_on_screen`（行ごと画面に無い）とは意味が重なるので、同じ行に両方は立てない（CHECK 制約 `ck_card_role_not_on_screen_exclusive`、Catalog は保存前にも止める）。ツリーの役職ノードには `[役職名は画面に無い]` を添え、一括入力は役職開始行の直後に `@label_not_on_screen` と書く
- **`theme_song_seq`**（`credit_card_roles`）は、その役職の行で主題歌のループ（役職テンプレの `{#THEME_SONGS}`、旧 `{THEME_SONGS}` も）が出す曲を絞る劇中順の範囲（`"N"` か `"N-M"`。`episode_theme_songs.seq` / `series_theme_songs.seq`）。NULL なら絞らない。役職テンプレは役職ごとに共通なので、主題歌のカードが 2 枚に分かれ挿入歌がカードごとに分かれて出る回（1 枚目に ED 主題歌と挿入歌 1 曲、2 枚目に挿入歌 2 曲など）は、カードごとの範囲を役職の行で持つ。テンプレ側の `seq=` と両方あれば両方を満たす曲だけを出す。主題歌の形式（`role_format_kind = 'THEME_SONG'`）の役職でだけ意味を持つ。ツリーの役職ノードには `[曲 N-M]` を添え、楽曲仮想ノードも範囲の曲だけを出す。一括入力は役職開始行の直後に `@theme_song_seq=N-M` と書く
- **`media_version`**（`credits`）はクレジット 1 本の版。値はそのクレジットが出る媒体の組（`SET('BROADCAST','BLURAY','STREAMING')`：`BROADCAST` = 本放送、`BLURAY` = Blu-ray、`STREAMING` = 配信）で、NULL（共通）が通常。本放送と Blu-ray・配信でクレジットのフォーマットが丸ごと違う作品だけ、同じ回・同じ種類（OP/ED）のクレジットを媒体の組ごとに並べて持つ（`BROADCAST` と `BLURAY,STREAMING` の 2 本など）。一意制約は「回（または作品）×種類×版」で、NULL どうしも衝突させるため生成列 `media_version_key`（NULL を空文字にしたもの）で張る。サイトはエピソード詳細・作品詳細で全版を「オープニングクレジット（本放送）」のように版の表示名を見出しに添えて描き、集計（関わった話数・役職の何回目・N 話連続・主要スタッフなど）は共通と本放送を含まない版だけで数える（本放送を含む版は表示だけ）。Catalog の新規クレジット作成で版を選び、一覧・プレビューの見出しに版を添える。話数コピーは版ごと写す
- **`media_version`**（`credit_cards`）はカード 1 枚の版で、値は `credits` と同じ媒体の組。NULL（共通）が通常で、媒体によって一部のカードだけが違う回は、クレジットを 1 本のまま、同じカードは共通で 1 回だけ持ち、違うところは 2 つの版のカードを隣どうしに並べる（本放送だけ違う回は `BROADCAST` と `BLURAY,STREAMING`、Blu-ray が本放送と同じで配信だけ違う回は `BROADCAST,BLURAY` と `STREAMING`）。サイトのクレジットと Catalog のプレビューは、隣どうしに並べた 2 つの版のカードの 1 組ごとに角丸の細い線の枠（`.card-versions`）を 1 つ作り、組の前の版を上半分（`.card-version-upper`）、後ろの版を下半分（`.card-version-lower`）に、地の色を分けて描く。半分の見出しは版の表示名（媒体の表示名を「・」でつないだもの：「本放送」「Blu-ray・配信」「本放送・Blu-ray」「配信」など）。前・後ろは、クレジットの中で 2 つの版がそろう最初の組で先に現れた版が前（どの組も片方の版しか無いときは本放送を含む版が前）で、片方の版にしか無いところは、もう片方の半分に「（なし）」を出す。共通のカードは枠に入れない。前のカードから続く声の出演の見出しの省き方は、上半分と下半分で同じ（どちらも枠の前の共通のカードからの続きとして描く）。集計（関わった話数・役職の何回目・主要スタッフなど）は組の後ろの版が本体で、共通と後ろの版のカードに加えて、前の版のカードのうち組になる後ろの版のカード（同じ枠の 1 組）に同じ人物・同じ会社がいないエントリを数える（前の版にしか名前の無い人を数え、両方に出る人は二重に数えない。SiteBuilder の `CreditTreeIndex.CardsByCreditId` が集計用、`CardsByCreditIdForDisplay` が描画用。組の割り出しは TemplateRendering の `CardVersionLayout.Plan`）。エピソード一覧・エピソード詳細のスタッフの札も後ろの版から組む。本放送の見出しは、後ろの版の 1 対 1 で当たる役職にラベル（画面の字）でつなぎ、1 対 1 で当たる役職が無いときだけ役職を作る。当たる役職も無く作るほどでもない見出し（Blu-ray では複数の役職に分かれる「3DCG」など）は、役職「画面の文字」（`ON_SCREEN_TEXT`）にラベルで見出しを持たせ、ほかの役職と同じく左の列に見出し・右の格子に名前で描く（テンプレを通さない）。Catalog ではクレジット一括入力のカードの中に版の単独行を書いて版を付ける（媒体を `broadcast`・`bluray`・`streaming` でカンマにつなぐ。`@broadcast`・`@broadcast,bluray`・`@streaming` など。`@homevideo` は `@bluray,streaming` の略）。ツリーのカードには`[本放送]` / `[Blu-ray・配信]` のように版の表示名を添える
- **TV の OP のタイトル**：作品のタイトルロゴが出る位置に、映画と同じ役職 `TITLE`（タイトル）のカードを置く。テンプレは映画と共通で、各話のクレジットでもその話の作品の題名を `{SERIES_TITLE}` で出す（映倫審査番号・CJ マークは映画だけの値なので TV では出ない）
- **`is_broadcast_only`** はブロック・エントリ単位のフラグ。本放送と円盤・配信でロゴ画像が違う等の差し替えを `is_broadcast_only=0`（既定行）と `=1`（本放送限定行）の 2 行並立で表現
- **`role_format_kind = 'THEME_SONG'`** の役職にはツリー上で楽曲仮想ノード（📀 Song）が自動表示される。`THEME_SONG_OP` / `THEME_SONG_ED` / `THEME_SONG_OP_COMBINED` / `INSERT_SONG` / `INSERT_SONGS_NONCREDITED` の 5 役職が該当
- **テンプレ DSL の連名の区切りの差し替え**：主題歌の連名のプレースホルダ（`{LYRICIST}` / `{COMPOSER}` / `{ARRANGER}` / `{MEDLEY_ARRANGER}` / `{SINGER}` / `{CHORUS}`）は `sep="…"` で名義の間の区切りを差し替えられる（例: `{ARRANGER:sep="/"}`、`{SINGER:sep="<br>with "}`）。DB の区切り（`song_credits` / `song_recording_singers` の `preceding_separator`）の代わりにテンプレの文字を HTML のまま入れ、`<br>` で改行する。構造化クレジットが無い曲（フリーテキスト）には効かない。名義ごとの部品は `SongCreditsRepository` / `SongRecordingSingersRepository` の `GetDisplayHtmlPartsAsync` で取る
- **歌唱の「(CV:」の縦そろえ**：`{SINGER}` / `{CHORUS}` に `cv_align=1` を書くと（例: `{SINGER:sep="<br>",cv_align=1}`）、名義が 2 つ以上の連名を 1 人 1 行に並べ、名前と「(CV:…)」を 2 列の表（クラス `cv-align`）の別の欄に入れて「(CV:」の頭を縦にそろえる。画面で短い名前の後ろを空けてそろえている作品用（魔法つかいプリキュア！の主題歌のカード）。「(CV:…)」の無い名義は 2 列をまたぐ。表にしているのは Catalog のプレビュー（IE の描画）でもそろえるため。サイトの幅 640px 以下では site.css が表をほどき、名前のすぐ後ろに「(CV:…)」を続けて、収まらなければ「(CV」の前で折る。部品ごとの「(CV:」の位置は `GetDisplayHtmlPartsAsync` の `cvStarts` で取る
- **CV の記号**：歌唱者の「キャラ(CV:声優)」の声優の前の記号は、`song_recording_singers.cv_label`（初出盤の表記。例: `CV.`、NULL なら `CV:`）で持つ。曲・盤・歌唱のページと平文の出力（`SingerHtmlBuilder` / `CreditText`）はこの記号で出す。Catalog の歌唱者編集の「記号」欄で入れる。クレジットの主題歌のカードは、曲のループに `cv="…"` を書くと（`{#THEME_SONGS:kind=ED,cv="CV."}`）、歌唱・コーラスの記号を行の記号に代えてその文字にする（画面の記号が盤と違う作品用。HUGっと！プリキュアの画面は「CV.」）
- **テンプレ DSL の作家の所属**：`{LYRICIST}` / `{COMPOSER}` / `{ARRANGER}` は、曲のクレジットの所属の出し方が `NAME_WITH_COMPANY` の行なら、名義のあとに「(所属)」を小さい字で添える（次の名義と同じ所属が続くときは最後の名義のあとにだけ。会社名義はリンク、自由記述は文字）。`COMPANY_ONLY` の行は会社名に実際の人物の括弧を添える。所属を出すかどうかは曲のクレジットで決まり、テンプレでは指定しない（曲のページ・作品のページの主題歌のカードと同じ出方）。部品は `SongCreditsRepository.GetDisplayHtmlPartsWithAffiliationAsync` で取る
- **映画の最後の画面の題名の行**：作品専用の `COPYRIGHT` テンプレで、`.film-end-title` の中に題名の行を 1 行ずつ `<span>` で並べると中央にそろう（`{TEXTS:sep="</span><span>"}`）。行ごとの字の大きさは style の `--film-end-title-l1`〜`l6`。`.film-end-row` は CJ マーク・© の行・映倫審査番号を左・中央・右に 1 行で並べる
- **映画のタイトルカードの画面の表記**：`{TEXTS}` はブロックの外（役職のスコープ）では、その役職の全ブロックの TEXT エントリを結合する。役職 `TITLE` の行に画面のタイトルの文字を持たせ、作品専用の `TITLE` テンプレで `{?TEXTS}{TEXTS}{/?TEXTS}{?!TEXTS}{SERIES_TITLE}{/?!TEXTS}` と書くと、文字を持つ行（作品名と表記の違うタイトル）だけ画面の文字で、ほかの行は作品名で出す
- **テンプレ DSL のメドレーの中身**：`{#THEME_SONGS}` の中に `{#MEDLEY_PARTS}…{/MEDLEY_PARTS}` を書くと、いまの曲がメドレーなら中身（`song_medley_parts`）の原曲を `part_seq` 順に 1 曲ずつ展開する。中では原曲が曲スコープになり、`{SONG_TITLE}` / `{LYRICIST}` / `{COMPOSER}` / `{ARRANGER}` が原曲の値になる（録音を持たないので `{SINGER}` / `{CHORUS}` は空）。メドレーでない曲では何も出さない（`ThemeSongsHandler.FetchMedleyPartsAsync`）
- **テンプレ DSL の作曲・編曲の同一と否定の条件**：`{SAME_COMPOSER_ARRANGER}` は作曲と編曲が同じ名義（連名も同じ）なら "1"、違えば空。`{?!NAME}…{/?!NAME}` は NAME の値が空のときだけ展開する否定の条件で、`{?SAME_COMPOSER_ARRANGER}…{/?SAME_COMPOSER_ARRANGER}` と `{?!SAME_COMPOSER_ARRANGER}…{/?!SAME_COMPOSER_ARRANGER}` で「作曲：」「編曲：」の 2 行に名前を 1 つだけ出す画面と、2 行に分けて出す画面を書き分ける
- **テンプレ DSL の作詞・作曲・編曲の同一の条件と英訳**：`{SAME_LYRICIST_COMPOSER_ARRANGER}` は作詞・作曲・編曲の 3 つが同じ名義（連名も同じ）なら "1"、違えば空で、「作詞・作曲・編曲：」の 1 行にまとめる画面を書き分ける。`{SAME_LYRICIST_COMPOSER}` は作詞と作曲が同じ名義なら "1"、違えば空で、同じ役職のテンプレの中で「作詞・作曲：」の 1 行にまとめる曲と「作詞：」「作曲：」の 2 行に分ける曲を書き分ける（`{?!SAME_LYRICIST_COMPOSER}` と組にする）。`{LYRICS_TRANSLATOR}` は曲の英訳（役職 `LYRICS_TRANSLATION`）の連名で、無い曲は空（`{?LYRICS_TRANSLATOR}英訳詞：{LYRICS_TRANSLATOR}{/?LYRICS_TRANSLATOR}` のように書く。`sep=` も効く）。曲のループ `{#THEME_SONGS:kind=INSERT,seq=2-4}` の `seq=N` / `seq=N-M` は、番号（`series_theme_songs` / `episode_theme_songs` の `seq`）がその値・範囲に入る曲だけに絞り、同じ区分の曲を「テーマソング」「挿入歌」のように別々の役職の欄に分けて出す。テンプレは役職ごとに共通なので、同じ役職をカードごとに分けて出す回は役職の行の `theme_song_seq` で絞る（両方あれば両方を満たす曲だけ）。`merge_same_song=1` を書くと、並びの中で同じ曲の録音が続く行を 1 曲にまとめる（歌唱 `{SINGER}` は各録音の歌い手を改行でつなぎ、版の名前 `{VARIANT_LABEL}` は空。画面が 1 曲の下に歌い手を並べる作品用）
- **テンプレ DSL の追加の編曲**：`{SONG_CREDIT:code=…}` は曲のループの中で、`code` に指定した追加の編曲（`STRINGS_ARRANGEMENT` ストリングス編曲・`ORCHESTRA_ARRANGEMENT` オーケストラ編曲・`BRASS_ARRANGEMENT` ブラスアレンジ）の連名を出す。曲の構造化クレジット（`song_credits`）にその役職の行が無い曲は空で、`{?SONG_CREDIT:code=BRASS_ARRANGEMENT}ブラスアレンジ：{SONG_CREDIT:code=BRASS_ARRANGEMENT}{/?SONG_CREDIT:code=BRASS_ARRANGEMENT}` のように行ごと出し分ける（条件 `{?…}` は名前の後ろの指定も読む）。`sep=` も効く。曲詳細の基本情報では、この 3 つを編曲の後ろにこの順で並べる（`SongCreditRoles.ExtraArrangements`）
- **テンプレ DSL のインストゥルメンタルの条件**：`{INSTRUMENTAL}` は曲のループの中で、その回（その映画）ではインストゥルメンタルで使った曲（`is_instrumental` = 1）なら "1"、違えば空。`{?INSTRUMENTAL}…{/?INSTRUMENTAL}` と `{?!INSTRUMENTAL}…{/?!INSTRUMENTAL}` で、曲名に「（インストゥルメンタル）」を添え「作曲・編曲」を 1 行にして「オリジナルボーカル曲」の見出しの下に元の歌の歌手を出す画面（魔法つかいプリキュア！の挿入歌）と、歌入りの画面を書き分ける
- **テンプレ DSL の曲の作品名**：`{#THEME_SONGS}` の中の `{SONG_SERIES_TITLE}` は、曲の作品（録音の作品 `song_recordings.series_id`）の正式タイトル。クレジットの作品と同じ作品の曲なら空なので、オールスターズ映画の劇中歌のように他の作品の曲にだけ作品名の見出しを付けるときに `{?SONG_SERIES_TITLE}{SONG_SERIES_TITLE}{/?SONG_SERIES_TITLE}` と書く
- **テンプレ DSL の本放送だけの曲**：版に `BROADCAST` を含むカードでは、同じ区分（OP・ED・挿入歌）・同じ位置（`seq`）に本放送だけの曲（`is_broadcast_only` = 1。`usage_actuality` が `BROADCAST_NOT_CREDITED` の行は除く）があれば、既定の曲の代わりにその曲だけを出す。`{BROADCAST_ONLY}` は曲のループの中で、本放送だけの曲なら "1"、違えば空。`{?BROADCAST_ONLY}…{/?BROADCAST_ONLY}` と `{?!BROADCAST_ONLY}…{/?!BROADCAST_ONLY}` で、既定の曲と行の形が違う曲を書き分ける
- **テンプレ DSL の連名の最後の区切り**：連名のプレースホルダで `sep="…"` と一緒に `last_sep="…"` を書くと、名義が 3 つ以上のとき、最後の名義の前だけその文字でつなぐ。`{ARRANGER:sep="<br>",last_sep="・"}` は、3 人の編曲を「1 人目（改行）2 人目・3 人目」と出す
- **テンプレ DSL の本放送のカード**：`{BROADCAST_CARD}` は、版に `BROADCAST` を含むカードの中なら "1"、共通のカードと Blu-ray・配信のカードでは空。`{?BROADCAST_CARD}…{/?BROADCAST_CARD}` と `{?!BROADCAST_CARD}…{/?!BROADCAST_CARD}` で、曲の外の役職（LABEL など）の表記を本放送のカードだけ変える。曲の行の書き分けは `{BROADCAST_ONLY}`
- **テンプレ DSL の `{PRODUCT:kind=…}` の表示の差し替え**：`{PRODUCT:kind=OST_MOVIE}` は作品に紐付くその種別の商品を 1 件引いて、商品名で商品詳細へリンクする。`label=…` を付けると、リンク先はそのまま表示の文字だけを差し替える（画面の表記が盤の商品名と違う作品用。`label` 内の `{SERIES_TITLE}` は作品の正式タイトルに置き換わる。例：`{PRODUCT:kind=OST_MOVIE,label=「{SERIES_TITLE}」Music Line オリジナル・サントラ}`）
- **テンプレ DSL の `{#BLOCKS:first|rest|last}`** はブロックの位置指定ループ。`{#BLOCKS}`（filter なし）は全ブロック

---

### Web 公開用静的サイト生成

`PrecureDataStars.SiteBuilder` はローカル MySQL の内容を読み出して Web 公開用の静的 HTML 一式を生成するコンソールアプリ。`precure.tv` での Web 公開を想定する。起動引数でテストモード（既定）と本番モードを切り替える 2 モード構成。ツール自体は AWS 連携を含まず DB → 静的ファイル変換のみ（成果物の S3 等への同期は手動 `aws s3 sync` 等を別途想定。本番モードへの同期自動化は次バージョンで検討）。

DB の各表の備考（`notes` 列。企業・商品・人物・ユニット・キャラ・本・エピソード・主題歌の使用・曲・録音・映画の劇伴など）は入力の覚え書きの欄で、サイトのどのページにも出さない。サイトに出したい添え書きは専用の列に持つ（エピソードのパートの `episode_parts.supplement`＝補足事項など）。

#### A. 前提・実行方法

1. Catalog GUI / Episodes GUI と同じ MySQL データベース（`precure_datastars`）が稼働
2. `PrecureDataStars.SiteBuilder/App.config.sample` を `App.config` にコピーし、`DatastarsMySql` 接続文字列を書き換え
3. 同じ `App.config` の `appSettings` で出力先・ベース URL・サイト名を指定:
   - `SiteOutputDir`: 本番モードの出力先ディレクトリ（絶対パス推奨。空のときは実行ファイル直下 `out/site/`）
   - `SiteOutputDirTest`: テストモードの出力先ディレクトリ（空のときは実行ファイル直下 `out/site-test/`）
   - `SiteBaseUrl`: canonical / OGP / sitemap.xml の絶対 URL 組み立て用ベース URL（末尾スラッシュなし、例 `https://precure.tv`）。空のときは canonical 出力をスキップ
   - `SiteName`: サイト名の英字ワードマーク（既定 `precure-datastars`）。規約系ページの地の文・Amazon アソシエイト参加表明・構造化データの `alternateName` に使う
   - `SiteNameJa`: サイト名の日本語キーワード部（例 `プリキュアデータベース`）。`SiteName` と合成した「`SiteNameJa`「`SiteName`」」形式の可視ブランド表記が `<title>` サフィックス・フッタのワードマーク・ホーム h1・`og:site_name`・シェアテキストに出る。ヘッダのワードマークは、固有名詞の `SiteName` を主役（大きく太く）にし、本値を肩書きとして小さく淡く前に添える（カギかっこなし。幅 560px 以下では肩書きを上の段に回した 2 段）。構造化データの `name` には本値のみを使う。空のときは英字ワードマーク単体の表記になる
   - `Ga4MeasurementId`: GA4 メジャメント ID。設定したままでよく、タグが実際に出力されるのは本番モードのみ。本番のタグでも、次の 2 つの場合は GA に何も送らない（Google のオプトアウトの仕組み `ga-disable-<ID>` を使う）。1 つ目はページのホスト名が `SiteBaseUrl` のホスト名と違うとき（本番の出力フォルダを手元のサーバーで開いたときなど）。2 つ目は計測しない印のある端末で開いたとき。どのページでも `?notrack=1` を付けて開くと、その端末のブラウザ（localStorage の `pcds-ga-off`）に印が残る。`?notrack=0` を付けて開くと印が外れる。付け外しをした後、アドレスバーからは `notrack` の指定だけが消える。計測しないときは、フッターの © の下に「この端末からの閲覧はアクセス解析の計測から外しています。」と出る
   - `AmazonAssociateTag`: Amazon アソシエイトのトラッキング ID（例 `yourtag-22`）。商品詳細の Amazon リンクに `?tag=` として付与しアフィリエイト計測に使う
   - `OgCardTitleFont` / `OgCardBodyFont` / `OgCardEmphasisFont` / `OgCardLabelFont` / `OgCardNumberFont` / `OgCardWatermarkFont`: OGP カードの書体ファイルのパス（見出し / 本文 / 左上の前置き / 事実行の頭のラベル（役職名など） / 大きい数字 / 透かし）。商用書体はリポジトリに同梱できないため、インストール済みファイルをローカルの App.config で指す（`%LOCALAPPDATA%` などの環境変数可）。空なら同梱の Noto Sans JP。指定したファイルが無ければ起動時に止まる
   - `OgCardFallbackFont` / `OgCardChineseFallbackFont` / `OgCardChineseBodyFallbackFont`: OGP カードで、地の書体に字形が無い字を補う書体のパス。見出し・前置きの書体に無い字は `OgCardFallbackFont`（近い太さの Pr6N の書体など）、それにも無い字（Pr6N に無い簡体字など）は `OgCardChineseFallbackFont` で組む。本文・数字・注意書きを見出しと別の書体にしたときは、その書体に無い簡体字だけを `OgCardChineseBodyFallbackFont` で補う。空なら補わない
   - `SubtitleTelopCacheDir`: サブタイトルのテロップ画像（`/subtitles/`）の作り置きの置き場（空のときは `%LOCALAPPDATA%\PrecureDataStars\SiteBuilder\subtitle-telops`）。テストと本番で共用する。出力ディレクトリの中を指すと起動時に止まる
   - `OgCardCacheDir`: OGP カード画像（`/og/`）の作り置きの置き場（空のときは `%LOCALAPPDATA%\PrecureDataStars\SiteBuilder\og-cards`）。テストと本番で共用する。出力ディレクトリの中を指すと起動時に止まる
   - `TelopPieceCacheDir`: OGP カードの見出しに載せるサブタイトルの装飾の作り置きの置き場（空のときは `%LOCALAPPDATA%\PrecureDataStars\SiteBuilder\telop-pieces`）。テストと本番で共用する。出力ディレクトリの中を指すと起動時に止まる
4. ビルド & 実行:
   ```bash
   # テストモード: SiteOutputDirTest へ生成。GA4 のタグは出力しない
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --test

   # 本番モード: SiteOutputDir へ生成。GA4 のタグを出力する
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --production

   # モードを指定せずに端末から実行すると、[T] テスト（Enter）／[P] 本番ビルドだけ／[D] 本番ビルド＋デプロイ を 1 回聞く。
   # P は SiteOutputDir へ書き出すだけで S3 には上げない。D は --production --deploy と同じで、
   # 本番ビルドのあと計画（アップロード・削除の件数と削除の一覧）を出し、削除があれば y/N で確かめてから反映する。
   # スクリプトやパイプ経由（標準入力か標準出力がリダイレクト）なら聞かずにテストモード
   dotnet run --project PrecureDataStars.SiteBuilder -c Release

   # 1 話だけテロップ画像を作り置きを使わずに描き直して本番へ上げる（--page は URL パスの部分一致）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --production --page /series/2009tv/12/ --refresh-telop --deploy

   # OGP カード画像を作り置きを使わずに全部描き直す（--page と併用すれば対象のページだけ）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --refresh-og

   # 直前の全体のドライラン（--production --deploy --dry-run）で作った出力を、作り直さずにそのまま上げる（deploy.ps1 の本番反映）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --production --deploy --yes --upload-only

   # ビルドの基準時刻を差し替えたテストビルド（日本時間。予告・雑誌の発売の前と後でページがどう変わるかを見る。--test と併用）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --test --as-of 2026-11-10T00:00

   # 出力に書き込まずに、今の出力との差分だけを出す（--page と併用できる。--deploy とは併用できない）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --test --diff

   # 今日がアニメ雑誌の号の発売日なら終了コード 0、そうでなければ 3（サイトは作らない。発売日の定時デプロイが使う）
   dotnet run --project PrecureDataStars.SiteBuilder -c Release -- --magazine-release-today
   ```
   - **まだ明らかになっていない回は出さない**（`PrereleaseEpisodeFilter`）：回の情報が明らかになる経路は、前の回の本編の後の予告（前の回の放送開始 + 28 分 40 秒）と、アニメ雑誌の号の発売（その回の放送日を掲載範囲に持つ号の `magazine_issues.release_date` の 0:00、日本時間）の 2 つだけとする。予告の後は誰にでもそのまま出し、号の発売から予告までは、サブタイトルをぼかしの枠に入れて早く見る設定の閲覧者にだけ見せる（既存のぼかし）。どちらもまだの回は、ぼかしの枠の中にも入れられない（HTML の中身は見える）ので、ビルドの時点で無い回として扱い、読み込みの直後にすべての索引から外す（ページ・一覧・話数・カレンダー・検索・記念日・サイトマップ・OGP カードに出ない。その回のパート・主題歌・使用曲・クレジットの行も外す）。号が号の表に無い回も、発売はまだとみなす。予告の時刻を持たない回（通算放送回の無いスピンオフなど）は対象にしない。発売前の号の掲載状態（`magazine_subtitle_status`）は、予告で明らかになった回でも出さない。DB を直接引くサブタイトル統計の SQL は、同じ回を `SubtitleStatsRepository` の除く条件で外す。前もって DB に入れた回は、こうして号の発売日の 0:00 の定時デプロイ（下の 7）で初めて出る
   - **出力の点検**（`PrereleaseOutputGuard`）：全体の生成と出力の掃除の後に、出さない回のページの URL（`/series/{slug}/{n}/`）とサブタイトル・ルビ付きの表記・読み（3 文字以上。そのまま・HTML に書いた形・JSON に書いた形）を、出力の文字のファイル（html・json・xml・txt・js など）すべてに照らし、見つかれば警告にする（警告があれば `deploy.ps1` の安全ゲートで公開しない）
   - **差分だけを出すビルド**（`--diff`）：出力・台帳（`{出力ディレクトリ}.files.json`）・sitemap の更新日の控えに手を付けず、今の出力と比べて増える・書き換わる・消えるファイルの件数と一覧（先頭 100 件）をログの最後に出す。全件の一覧は出力の隣の `{出力ディレクトリ}.diff\_diff.txt` に書く。各行は「＋（増える）／～（書き換わる）／－（消える）」と相対パス。増える・書き換わるファイルの中身も `{出力ディレクトリ}.diff` に同じ相対パスで置くので、今の出力と 1 ファイルずつ見比べられる。違いが無ければ `IDENTICAL` と出す。差分ディレクトリは `--diff` のたびに作り直す。作り置き（OGP カード・テロップ画像）はふつうのビルドと同じに使い、足りないものは描いて足す。`--page` を付けると対象のページだけを比べる（消えるファイルは数えない）。まだ出さない回の出力の点検はしない
5. 出力先に静的 HTML 一式と `assets/site.css` が生成される。ビルドログ先頭に現在のモードと出力先が明示される。出力は前回のものを残したまま、中身が変わるファイルだけ書き、全体ビルドの最後に今回の出力に属さないファイルを消す（下記「出力の書き出し」参照）。Build Summary に「書いた / 変わらず / 消した」の件数と OGP カードの作り置きの効きが出る
6. 本番への反映は `scripts/deploy.ps1`（ドライランで差分と警告を確かめ、安全なら反映）。最初に 3 つの道具（SiteBuilder・ArtTrackRefresh・AmazonSync）を `scripts/deploy-tools.slnf` で 1 度だけ Release でビルドし、以後はできた exe を直に呼ぶ。ビルドの直後に「出す中身の点検」をし、合わなければ本番に何も上げずに止める（ドライランでも止め、`-Force` でも飛ばさない）。見るのは、サイトの中身に効く所にコミットしていない変更（変更・追加・削除。git が無視するファイルは除く）が無いかと、SiteBuilder の bin のテンプレート（`Templates`）と静的ファイル（`wwwroot`）が元のファイルとバイト単位で同じか（bin にだけあるファイルも止める）。サイトの中身に効く所は、デプロイでビルドする道具（`deploy-tools.slnf`）と、その参照をたどった部品のプロジェクトのフォルダ、ビルドの設定（`Directory.Build.props`・`Directory.Packages.props`）で、毎回その場で求める。README・CHANGELOG・道具のスクリプトなど、サイトに出ない所の書きかけは見ない。コラムの原稿（content のリポジトリの `articles/`）は、本番に出るコラム（下書きの印 `draft: true` が無く、公開日時を過ぎた原稿。コミット済みの版か作業フォルダの版のどちらかがこれに当たるもの）と、その画像のフォルダに、コミットしていない変更があれば止める。本番のビルドは作業フォルダの原稿をそのまま読むため。下書きのコラムの書きかけでは止めない。ビルドはファイルの更新時刻で写すかを決めるので、元のファイルを古い更新時刻のまま戻すと、bin に書き換えたほうが残るため。配信音源の確かめ直しと Amazon の画像の取り直しは、別々の表しか書かないので同時に流す。本番反映はサイトを作り直さず、ドライランで作った出力をそのまま上げる（SiteBuilder の `--upload-only`。全体のドライランは出力の隣に控え `{出力ディレクトリ}.pending-deploy.json` を書き、全体のビルドは始めにそれを消すので、控えがあるのはドライランで作ったままの出力のときだけ。控えには公開記録に書く人物・キャラ・企業・ユニットの URL を残し、上げ終えたら公開記録に書いて控えを消す）。サイトの文章の点検は本番反映と同時に回し、結果は反映の後に出す。DB で消した・改名したものに伴うページの削除はそのまま通し、件数をログに出す。OGP カード（`og/` の下）を除いた削除が 100 件を超えたとき（生成の不具合でページがまとめて消えた疑い）と、ビルド警告があるときは反映を止める（内容を確かめたうえで `-Force` を付ければ続行）。ビルドの前に `PrecureDataStars.ArtTrackRefresh` で配信音源を確かめ直し（「商品・ディスク管理画面」の「配信音源の取り込みと再確認」）、失敗したときは反映しない。`-DryRunOnly` でも確かめ直しは流す。2 つのデプロイが同時に走らないよう、名前付きの mutex（`Global\precure-tv-deploy`）で 1 つずつにし、後から来たほうは先のデプロイが終わるまで最大 2 時間待つ。手で流した回も定時の回も 1 回ごとに `%LOCALAPPDATA%\precure-datastars\deploy.log` へ記録を追記する。書くのは、始めた時刻、手動か定時か、wintools とコラムの原稿のリポジトリ（content）のコミットと未コミットの件数、差分の件数、結果（反映した・差分なし・ドライランだけ・安全ゲートで止めた・失敗とその理由）、かかった時間。区画ごとの CSS の大きさ（SiteBuilder の「CSS 区画：」の行）も写す。知らせ（「CSS 区画の知らせ：」の行。区画が急に小さくなった・site.css の点検に当たって全部入りに戻した）は、公開を止めずに記録へ写し、定時の回では Windows の通知も出す。区画の CSS（`assets/css/` の下）は Cache-Control を 5 分にして上げ（ほかの CSS・JS は 1 日）、1 本でも変わったときは CloudFront の消し込みを `/assets/css/*` の 1 本にまとめる（URL の `?v=` 付きの写しも消える）
   - 区画ごとの CSS を確かめる道具：`node scripts/verify-css-bundles.mjs`（全体のテストビルドの後。出力は App.config の `SiteOutputDirTest`、`--site` で別の出力も指せる）。手元の Chrome を画面なしで動かし、控えの見本の URL を幅 390・960・1280px で開く。区画の CSS の規則が site.css の並びのとおりか、ボタン・切り替え・タブ・details・検索を押した後も区画から落とした規則のセレクタ（疑似クラスと属性の値を外して広げた形）に当たる要素が無いか、落とした規則が要る語のうち区画に無い語が操作の間に現れなかったか、JS のエラーと読み込みの失敗が無いか、読まなかった JS が扱う要素がページに無いかを見る。抜き取りのページでは同じ DOM のまま区画の CSS を全部入りの site.css に差し替えて、全要素の計算後の見た目が同じかも比べる。見つかれば終了コード 1。site.css を直したら、全体のテストビルドの後にこれを回す（`--page` のビルドは、site.css が変わると全部入りの site.css で描くので、振り分けを確かめられない）
7. 定時の本番デプロイ：`scripts/scheduled-deploy.ps1` が、リポジトリの作業フォルダで `deploy.ps1` を流す。手動のデプロイとまったく同じことをし、コードはその時点の作業フォルダのもの（サイトの中身に効く所に未コミットの変更があれば、下の「出す中身の点検」で止まり公開しない）、`App.config`・出力先・作り置き（OGP カード・テロップ画像）も手動と同じものを使う。公開日時のあるコラムは、公開日時を過ぎるまで出ない。経過は `%LOCALAPPDATA%\precure-datastars\scheduled-deploy.log` に追記する。安全ゲートで止まったときや失敗したときは公開しない。`-DryRunOnly` で差分の確認までを試せる。`scripts/register-deploy-task.ps1` で毎日 6:00 と毎週水曜・土曜の 8:30（コラムの公開時刻）に動くタスクをタスクスケジューラに登録する（スリープなら起こし、動けなかったときは次に使えるとき）。6:00 の回は毎日動き、Amazon の画像 URL を取り直して公開し直す（画像のリンクの保存は最長 24 時間）。水曜・土曜の 6:00 の回はコラムの下準備も兼ね、前回からのコードの変更と DB の更新を先に流しておく（コードを変えた後の最初のビルドは OGP カードの描き直しで数分かかる。公開日時 8:30 のコラムはまだ出ない）。8:30 の回は差分がほぼコラムだけになるので短時間で終わる。6:00 の回が 8:30 を過ぎても動いていれば、8:30 の回は終わるのを待ってから動く。サイト全体を作り直すので、その時点の DB の内容も一緒に公開される。公開できなかったとき（安全ゲートで止まった・失敗した）は Windows の通知を出す。6:00 の回で止まれば、8:30 までに直すか判断できる。アニメ雑誌の号の発売日の回は別のタスク（既定「precure-datastars magazine release deploy」）で、毎日 0:00 に `scheduled-deploy.ps1 -MagazineReleaseOnly` を動かす。SiteBuilder の `--magazine-release-today` で今日が号の発売日かを確かめ、発売日のときだけデプロイして、その号で明らかになる回を早く見る設定の閲覧者に 0:00 から出す（発売日でなければログに 1 行書いて終わる。`register-deploy-task.ps1` の `-MagazineReleaseAt` で時刻を変え、空文字なら登録しない）
   ```powershell
   .\scripts\scheduled-deploy.ps1 -DryRunOnly   # 本番に出さずに試す
   .\scripts\scheduled-deploy.ps1 -TestNotification   # 公開できなかったときの通知だけを出す
   .\scripts\scheduled-deploy.ps1 -MagazineReleaseOnly   # 今日が雑誌の号の発売日のときだけデプロイ（0:00 の回）
   .\scripts\register-deploy-task.ps1           # 毎日 06:00 と毎週水曜・土曜の 08:30、雑誌の号の発売日の 00:00 に登録
   .\scripts\register-deploy-task.ps1 -Unregister
   ```
   - 販売中の商品の定時の点検：`scripts/scheduled-shop-check.ps1` が、作品詳細・各話の詳細・トップページの「販売中の商品」の枠の候補を点検する。候補は作品に結び付く音楽商品（その作品の盤を持ち、CD の ASIN がある商品。自動で拾う）と、手で入れる行（`series_shop_items` の `is_enabled = 1` の行。商品の表に無い Blu-ray や、別の作品のページにも出したい商品に使う）。まず `PrecureDataStars.AmazonSync --shop-check` が Creators API で出品を調べ、売られているかと在庫の種別を書き戻す（音楽商品は `product_shop_states`、手で入れた行は `series_shop_items`。どちらも枠に出す画像の URL も取り直す。枠は 52px で出すので、Amazon が返す小さい画像〔medium、160px〕を残し、無ければ large を残す）。新品を Amazon.co.jp 本体が売っていて、在庫あり（残りわずかを含む）か予約受付中で、カートに入る出品があるときだけ「売られている」とする。定時の点検が確かめるのは、手で入れた行と、発売から 1 年以内（発売前を含む）の音楽商品だけ。それより前の音楽商品は、本番デプロイ（`deploy.ps1`）がビルドの前に流す `--shop-check --all` で 1 日 1 回確かめる。Creators API が問い合わせ直しても時間切れのときは、何も書き換えずに前の点検の結果のまま 0 で終える（本番デプロイの前の点検でも、デプロイは止まらない）。続けて `PrecureDataStars.SiteBuilder --publish-shop-items` が DB の行から枠のファイル（作品ごとの `/shop/{作品 ID}.json` と、トップページの `/shop/home.json`）を組み立て、本番のファイルと中身が違うものだけを S3 に上げ直して、CloudFront のそのパスのキャッシュを消す。サイトは作り直さない。枠の中身はページの HTML に入っておらず、ページを開いたときに `shop-box.js` が自分のファイルを読んで描くので、ファイルを上げ直すだけでその作品の全ページの枠が変わる。1 つの枠に出すのは 5 件までで、発売前（予約受付中）の手で入れた行、発売前の音楽商品（発売日の近い順）、発売済みの手で入れた行、発売済みのボーカルベストとサントラ（新しい順）、発売済みのそれ以外の音楽商品（新しい順）の順に選ぶ。トップページは全作品を通して同じ順で選ぶ。道具は Release でビルド済みの exe をそのまま使う（exe が無いときだけ 1 度ビルドする）。経過は `%LOCALAPPDATA%\precure-datastars\scheduled-shop-check.log` に追記する。変わりが無い回は 1 行、上げ直した回と失敗した回は道具の出力も残す。失敗したときは Windows の通知を出す（失敗が続いている間は最初の 1 回だけ）。`-DryRun` を付けると、Amazon には確かめるが DB にも本番にも書かない。`scripts/register-shop-check-task.ps1` で、15 分おき（`-IntervalMinutes` で変えられる）に動くタスク（既定「precure-datastars shop check」）をタスクスケジューラに登録する。スリープからは起こさない。前の回がまだ動いていれば、その回を飛ばす。手で入れる行は SQL で入れる（作品・ASIN・商品名・媒体の札・発売日・並び順）
   ```powershell
   .\scripts\scheduled-shop-check.ps1            # 点検して、変わっていれば枠のファイルを上げ直す
   .\scripts\scheduled-shop-check.ps1 -DryRun    # DB にも本番にも書かずに試す
   .\scripts\register-shop-check-task.ps1        # 15 分おきに動くタスクを登録
   .\scripts\register-shop-check-task.ps1 -Unregister
   ```
8. 放送後のリンクの自動取り込み：`scripts/scheduled-episode-links.ps1` が `PrecureDataStars.EpisodeLinkSync` を Release でビルドして動かし、TV の各話の、放送後に公式から出るリンクを episodes の空の列にだけ書く（入っている値は上書きしない。`updated_by` は `EpisodeLinkSync`）。対象は本線の TV（kind_code='TV'）だけ。サイトに出るのは次の本番デプロイ
   - あらすじ（`toei_anim_summary_url`）・ラインナップ（`toei_anim_lineup_url`）：同じ作品で URL の入っている話数のいちばん近い回の URL の話数の部分（`/{話数}/`）を差し替えて組み、転送を追わずに開いて、200 で返り本文にその回の「第N話」があれば書く。まだ無い回のページは東映アニメーションのトップへ転送される。作品の最初の 1 話は手で入れる
   - 予告（`youtube_trailer_url`）：プリキュア公式 YouTube チャンネルの新着（YouTube Data API v3 の `playlistItems.list` で、チャンネルのアップロードの再生リストの先頭 15 本を読む。1 回 1 ユニットで、`-Watch` の 3 時間で 2,160 ユニットほど。API キーは App.config の `YouTube.ApiKey`）から、題が「{作品名}　第N話 予告「{サブタイトル}」」のもの（NFKC で正規化して比べる）。予告の題のサブタイトルが `title_text` と違うときは書かずに知らせる。その回が DB に無いときは、引数なしの回では回を作らずに知らせる（`-Watch` の回は下のとおり仮で作る）。サブタイトルが空の回には書いて、予告の題を知らせる
   - `-Watch`（日曜 9:00 の回）：今日放送の回のあらすじのページと次の回の予告が出るまで 5 秒おきに見続け、そろったら終わる。12:00 までにそろわなければ知らせる。ラインナップは見ない。今日放送の回が無ければ何もしない。待っている間は、窓のいちばん下の 1 行に、待っているもの・YouTube を最後に読めた時刻・12:00 までの残りを出して書き換え続ける（ログには残さない。ツールが `[status] ` を頭に付けて出す行を、スクリプトが書き換えの 1 行にする）
   - `-Watch` で次の回の予告が出たとき、その回が DB に無ければ予告の題から回を仮で作る（`created_by` も `EpisodeLinkSync`）。話数・通しの番号（全話・放送回・ニチアサ枠）は前の回に 1 を足し、放送日時は前の回のちょうど 1 週間後（休止は考えない）、尺は前の回と同じ。サブタイトルは予告の題の「」の中を正規化せずにそのままの字で入れ、ルビ付き表記はサブタイトルの空白を改行にしただけのもの、文字統計は Episodes の保存と同じ形で作り、ふりがなは空にする。予告の URL も一緒に入れる。episode_id が放送順の連番からずれないよう、作る回がいちばん後の放送で、前の回が通しの番号でもいちばん後のときだけ作り、そうでなければ知らせるだけにする。回はあるのにサブタイトルが空なら、サブタイトル・ルビ付き表記・文字統計を同じように入れる。作った・入れたときは、ふりがな・ルビ・改行の位置・放送日を確かめるよう知らせる。引数なしの回は、DB に無い回を作らずに知らせるだけ
   - 主題歌（`episode_theme_songs`）：放送済みで紐付けが 1 行も無い回に、前の話の OP・ED（`is_broadcast_only=0`）を `created_by`・`updated_by` を `EpisodeLinkSync` にして写す。挿入歌は写さない。前の話が本放送限定の曲を持たない、OP・ED が 1 つずつの形のときだけ写し、そうでなければ写さずに知らせる（放送から 2 日を過ぎた回はログだけ）。日曜の見続ける回では放送後の最初の 1 回、毎日 5:50 の回では範囲内の放送済みの回を古い順に見る。写したときは、ED が前の話と同じかを確かめるよう知らせる
   - `--date yyyy-MM-dd`（ツールの引数。`--watch --dry-run` と一緒のときだけ）：見続ける回の「今日」を差し替えて試す。過ぎた日なら 1 回見て終わる
   - 引数なし（毎日 5:50 の回）：放送日時がいまの前後（過去 28 日・先 21 日）の回のうち、放送済みの回のあらすじ・ラインナップと、新着一覧に出ている予告を 1 回見て回る（ラインナップは放送から数日遅れで出る）
   - 断られたとき（429・5xx）とつながらないときは、その相手だけ間隔を広げる（10 秒から倍々に最長 5 分）。YouTube Data API のそれ以外の断り（403 のクォータ超過・キーの誤りなど）は待っても直らないので、その実行の間はもう YouTube を見ずに知らせる（`-Watch` は予告を待つのをやめる）
   - 経過は `%LOCALAPPDATA%\precure-datastars\episode-links.log` に追記する。知らせることがあったときと失敗したときは Windows の通知を出す（通知の組み立ては定時デプロイと同じ `scripts/show-toast.ps1`）。始めの Release のビルドは、同じ時刻に始まるほかの定時のタスクと重ならないよう、`scripts/build-lock.ps1` の名前付きの鍵で 1 つずつ行う（後から来たほうは最大 10 分待つ）。`register-episode-links-task.ps1` で 2 つのタスク（日曜 9:00 の見続ける回・毎日 5:50 の回）を登録する
   ```powershell
   .\scripts\scheduled-episode-links.ps1 -DryRun           # 書かずに 1 回見て回る
   .\scripts\scheduled-episode-links.ps1 -Watch            # 今日の回の分がそろうまで見続ける
   .\scripts\register-episode-links-task.ps1              # 日曜 09:00 と毎日 05:50 に登録
   .\scripts\register-episode-links-task.ps1 -Unregister
   ```
9. サイトの文章の点検：`scripts/check-site-copy.ps1` が出力フォルダの HTML を読み、一覧・入口の冒頭文（OGP カードのリード文と同じ文）で同じ結びが 3 本以上の別々の文にあるもの、冒頭文・meta description の問いかけ・ダッシュ・飾りの引用符・誘いの言い回し、外に出さない内部用語（HTML・JS・CSS）を数えて知らせる。止めはしない。`deploy.ps1` がドライランの後に、本番反映と同時に回す。出力の HTML・JS・CSS は 1 度だけ列挙して論理コア数に分けて並列に読み、内部用語は正規表現でなく序数の文字列検索で探す。`-SiteDir` でテストの出力も点検できる（省略時は `App.config` の `SiteOutputDir`）
10. OGP カードの見本の差し替え：`scripts/og-gallery-refresh.py` が、見本のページ（カードを並べた HTML）の各カードを出力フォルダの `og/` の画像に差し替えた HTML と画像のフォルダを作る
   ```powershell
   python -I scripts/og-gallery-refresh.py <見本の HTML> <サイトの出力フォルダ> <作業フォルダ> --from img5 --to img5
   ```

#### B. 生成されるページ

全ページのヘッダに置くグローバルナビは `シリーズ｜プリキュア｜キャラ｜音楽｜本｜クリエイター｜統計｜フォント｜このサイトについて` の後に区切り（縦線。スマホのメニューでは横線）を入れて `コラム`（`PageRenderer.GlobalNavDefinition`。「キャラ」「本」はナビだけの短い呼び名で、ページの見出しは「キャラクター」「書籍」）。現在のページが属する項目を強調する。本番ビルドでは、準備中のセクション（`PageRenderer.ProductionHiddenNavUrls`。いまは無い）をナビから外す。

| URL パターン | 内容 |
|---|---|
| `/` | サイトトップ。シリーズ一覧をグリッド表示し、本サイトの特徴を紹介。meta description はタグライン「プリキュアまるごとデータベース。」に収録の数（TVシリーズの作品の数と話の数・映画・プリキュア・キャラクター・歌・クリエイターの人物と企業・団体）を続けたもの。数はトップの OGP カードの札と同じ数え方で、ビルドのたびに出し直す。JSON-LD の WebSite の説明はタグラインのまま。本文の数の箱の話の数（放送済みの本線の TV の話）のラベルは「TVシリーズの話」。 |
| `/about/` | サイト案内。目的、このサイトを作った理由、運営者（X アカウント・プリキュアでの活動の経歴）、運営費と広告（広告配信サービスは使わず広告枠を置かないこと、Amazon アソシエイトに参加する理由と紹介料の使い道）、サイトの方針、権利表記、運営情報ページの案内 |
| `/about/sources/` | データの出典と収録の決まり。エピソード・パート尺・クレジット・主題歌の使用・楽曲・劇伴・音楽商品・書籍・人物・キャラクター・記念日の種別ごとに、どこから採ったかを説明する。各ページ末尾の引用ボックスとサイト案内から案内する |
| `/privacy/` | プライバシーポリシー。Cookie とブラウザへの保存（localStorage）、アクセス解析（GA4）、アクセスログ、広告（広告配信サービスは使わず、Amazon アソシエイトのリンクだけ）、外部への情報送信の一覧、お問い合わせで受け取る情報、オプトアウト。末尾に改定日。「アクセスログについて」の節では、配信サーバー（Amazon CloudFront）が残すアクセスログの項目（日時・URL・IP アドレス・ブラウザの種類・参照元）、使い道、30 日で消えることを示す |
| `/disclaimer/` | 免責事項。情報の正確性、著作権と商標権の整理（根拠は折りたたみ）、サブタイトル画像と書体の見本（本編と同様のフォントで当サイトが描いた画像であること、フォントのライセンス、使用フォントの一覧〔`fonts` の描く書体ごと。作品と、その作品で使っている場所を添える〕の折りたたみ）、当サイトの内容の利用、外部リンク、Amazon アソシエイトと商品画像、配信音源、準拠法と管轄、運営の変更。末尾に改定日 |
| `/contact/` | お問い合わせ。X とメールの 2 窓口、誤りの報告の仕方、ご本人・所属先の方への案内（載せている情報の範囲）、引用・取材のご依頼、返信について |
| `/series/` | 全シリーズ索引。種別・話数併記。構造化データに ItemList（一覧の並びで、個別のページの URL と名前）を置く。 |
| `/series/{slug}/` | シリーズ詳細。基本情報 → 関連作品 → プリキュア（TV 系だけ。映画系は出さない）→ メインスタッフ → 主題歌・挿入歌 → クレジット → BGM リスト → エピソード一覧 → 劇伴 → 関連記事 → 外部サイト。関連記事は、`series_related_links` の行（precure.news の記事、その作品が主題のコラムなど）を並び順で並べ、無ければ節ごと出さない。別のサイトの記事は新しいタブで開く。作品の読み（`series.title_kana`）があれば、題の下に出し、meta description の頭に「『作品名』（読み）。」を置き、構造化データの `alternateName` に載せる（題の字と検索で打たれる字が違う作品のため。略称 `title_short` は出さない）。本線の TV シリーズの meta description は、プリキュアシリーズの何作目かを言う。放送中・放送済みの作品は最後に「。プリキュアシリーズ第1作」と添え、放送が始まる前の作品は頭に置いて、放送開始日を日まで言い「（見込）」を添える（「プリキュアシリーズ第24作『作品名』（読み）。2027年2月7日（見込）放送開始の TV シリーズ（全 50 話見込）。キャラクター・キャストは未発表」。キャラクターが登録されたら「未発表」の代わりにプリキュアと声優を言う）。放送が始まる前の本線の TV シリーズで、キャラクターもメインスタッフもまだ無いときは、基本情報の下に「これからの発表」の段を出す（まだ発表されていないこと、ここ 5 作のキャラクターとキャストの発表日、コラムへのリンク。5 作の発表日は `SeriesGenerator.PastCastAnnouncements` の表） |
| `/series/{slug}/{seriesEpNo}/` | エピソード詳細（中核ページ） |
| `/creators/` | クリエイターのランディング。スタッフ / 声の出演 / 音楽制作 / 歌唱の 4 カードを案内する |
| `/creators/staff/` | スタッフ一覧。役職順（既定）/ 五十音順 / 初参加順（シリーズ別セクション）/ 参加回数順 の 4 タブ。役職順は「TV シリーズでクレジットされた役職」「映画でクレジットされた役職」「オトナシリーズでクレジットされた役職」の 3 つの組に分け、それぞれを作品ごとの節に分ける（どの組も、その種類で初めてクレジットされた作品。節は放送開始・公開順で、見出しは初参加順と同じ「作品名（年）」。左のもくじは「TV」「映画」「オトナ」の下に作品を 1 段下げて並べる）。開いたときは、映画の組には TV に無い役職、オトナシリーズの組には TV にも映画にも無い役職だけが並ぶ。役職順以外は人物と企業・団体を 1 リストに混在（個人/団体バッジ＋絞り込みトグル）。一度もクレジットの無い役職は索引にも役職詳細ページにも出さない。主題歌・挿入歌の使用を経由した関与（楽曲の作家・歌唱）は数えず、作詞・作曲・編曲・歌唱系の役職も役職順に載せない（音楽制作・歌唱ページに分ける）。TV・映画・オトナシリーズ（種別 OTONA）のクレジットを合わせて載せ、各行に参加回数を 📺・🎥・🌙 の札で出す。見せる種類は、タブの下の段の「📺 TV / 🎥 映画 / 🌙 オトナ」のボタンで切り替える（下記「TV・映画・オトナの出し分け」）。タブは 1 つが 1 ページで、役職順が `/creators/staff/`、初参加順が `/creators/staff/debut/`、参加回数順が `/creators/staff/count/`。初参加順と参加回数順は行が多いので、さらにページを分ける（2 ページ目からは `/creators/staff/debut/2/` の形。下記「タブが 1 つ 1 ページの一覧」） |
| `/creators/roles/{role_code}/` | 役職詳細。当該役職に関わった人物・企業/団体を 1 リストに混在し（主題歌・挿入歌の使用を経由した関与＝曲の作家・歌唱は数えない。曲のクレジットは音楽の役職詳細に出る）、五十音順 / 初担当順 / 担当回数順 のタブで切替。初担当順はこの役職で初めてクレジットされた作品ごとの節に分ける（一覧のページの初参加順は、役職を問わず初めてクレジットされた作品で分ける）。歌系・音楽の役職詳細の並べ替えも初担当順で、歌系（作詞・作曲・編曲）の役職詳細は、この役職で初めて担当した録音の作品ごとの節に分ける（TV・映画を混ぜた放送開始・公開順）。最後に年表タブ（担当の移り変わりの線表。下記）を置く。TV・映画・オトナシリーズのクレジットを合わせて載せ（オトナシリーズだけの役職にもページがある）、各行に担当回数を 📺・🎥・🌙 の札で出す。見せる種類は「📺 TV / 🎥 映画 / 🌙 オトナ」のボタンで切り替える（下記「TV・映画・オトナの出し分け」）。年表はオトナシリーズの話を藍の帯で描き、🌙 だけを入れているときはオトナシリーズの作品ごとの帯の線表に切り替える。役職を統合して無くなった役職のページは、転送表（`EntityUrlRegistry.RetiredPageRedirects`）で統合先へ 301 する（`/creators/roles/film_lab_coordinator/` → テクニカルコーディネーター、`/creators/roles/art_setting/` → 美術デザイン）。題（`<title>`・og:title）は「歴代プリキュアの脚本一覧」の形（タブを別のページにした役職は「歴代プリキュアの原画一覧（担当回数順）」）。見出し・パンくず・OGP カードは役職名のまま。構造化データに ItemList（担当の多い順に上から 50 件の人物・企業・団体のページと、全体の件数。タブを別のページにした役職は元の URL のページだけ）を置く。 |
| `/creators/music-production/` | 音楽制作一覧。役職（既定。`roles.music_credit_group` の区分ごとに役職を並べ、役職詳細へ送る。歌唱系の役職は歌唱ページが担うので載せない）/ 歌（詞曲）（`song_credits` と曲・録音に付いた `music_credits` の作詞・作曲・編曲）/ 歌（演奏）（曲・録音に付いた `music_credits` の演奏・コーラス等と、歌唱ページの歌手に載らない人の本人名義での歌唱（コーラスだけ・メンバー名を出さないユニットのメンバーだけ）。役職バッジは歌唱者行の役職（歌・コーラス等））/ 劇伴（作編曲）（`bgm_cue_credits` と劇伴セッションに付いた `music_credits` の作詞・作曲・編曲）/ 劇伴（演奏）（劇伴セッションに付いた `music_credits` の演奏・コーラス等）/ 制作（どこに付いたものも含むレコーディング・音盤製作）の 6 タブ。歌は録音の単位（🎵。作詞・作曲・編曲の曲はその曲のすべての録音、録音に付いたクレジットはその録音。表では「曲」と書く）、劇伴と制作は作品単位で TV シリーズ（📺）と映画（🎥）に分けて数える（演奏者はセッション単位でしか関わりが分からないため）。制作のうち盤に付いたクレジットは盤（商品）単位（💿）で数え、作品には重ねない（初参加の節は、盤の発売日に放送していた本線の TV シリーズで決める。何年分かをまとめた BOX やコレクションを収録した最も古い作品の節に落とさないため。発売日が分からなければディスクに登録されたシリーズ。音楽の役職詳細の初担当順も同じ）。多い順はこれらの合計で並べる。一覧タブの中は「初参加順 / 多い順」を切り替え、初参加順はスタッフ一覧と同じ「シリーズ名（年）」見出しのシリーズ別セクション（歌は初参加の曲の出典シリーズ、劇伴は作品）。歌唱ページの初参加順・キャラクタータブも同じ見出しにそろえる。盤だけに付くスタッフは歌・劇伴に数えず、役職タブからたどる。作詞・作曲・編曲以外の音楽の役職は役職詳細（`creators-music-role-detail.sbn`）を持つ。役職詳細は担当した人物・団体を 1 行ずつのアコーディオンで並べ、閉じた状態は作品の数（📺 TV / 🎥 映画 / 🌙 オトナ。劇伴の作品と作品のクレジットの作品を合わせ、同じ作品は 1 つ）・歌の数（🎵。録音で数える）・盤の点数（💿）のバッジ、開くと担当先を作品のクレジット（1 作品 1 行、TV 系は担当した話数の範囲を添える）/ 劇伴（1 作品 1 行、担当した録音回を添える）/ 歌（曲・録音ごとに 1 行）/ 盤に分けて出す。作品のクレジットは、音楽クレジットの役職（音楽ディレクター・ミュージシャンコーディネイトなど）が作品のクレジットにも出るときだけで、そのときはスタッフの役職詳細を別に作らず、この 1 ページにまとめる（同じ URL に 2 つのページを書かない）。年表にも作品のクレジットの話・映画を描く。役職のページの題と人物・企業のページの見出しでは、作品のクレジットの役職と同じ名前の音楽の役職を「スペシャルサンクス（音楽）」のように括弧書きで見分け、盤・曲・劇伴のページのクレジットの表と音楽制作のページでは括弧書きを外す。並びは「初参加順（初参加の作品ごとの見出し）/ 参加数順（バッジの合計）」を切り替える |
| `/creators/singers/` | 歌唱一覧。録音の歌唱者（`song_recording_singers`）を歌・コーラス・台詞の別なくユニットのメンバーまで展開して集計する。歌手（人物単位。本人名義での参加）とキャラクター（キャラ × 声優の組。「キャラ名(CV: 声優)」で、プリキュアは「変身前 / 変身後」の名義を並べる）とユニット（歌唱者の行の名義そのもの（主名義・「/」で並べる相方）がユニット名義のもの。下記 `/units/{名前}/`）の行を 1 つのリストに並べ、行頭のアイコン（歌手 = 人 / キャラクター = 星 / ユニット = 2 人の人影）で区別する。初参加順（既定。初参加の録音の出典シリーズ別セクション。同じ録音で初参加した行は歌手 → ユニット → キャラクターの順）/ 参加曲数順の 2 タブで、タブの下の「すべて / 歌手のみ / プリキュアシンガーのみ / キャラクターのみ / ユニットのみ」で絞り込む（年表タブの行と件数にも効く）。プリキュアシンガーは本線の TV シリーズの各話の主題歌（OP・ED。本放送だけの主題歌を除く）を本人名義で歌った方と、メンバーが全員その方々のユニット（`PrecureSingerPersons`。行の `data-precure-singer`）。歌手の行に載るのは、本人名義で歌・台詞を 1 回でも担当した人だけ（メンバーを展開しない（`expand_unit_members` = 0）ユニット名義のメンバーとしての参加は数えない）。その人のコーラスや名前の出ないユニットでの参加も曲数・初参加に数える。これに当たらない人の本人名義での参加（コーラスだけ・DarkSingers のような名前の出ないユニットのメンバーだけ）は歌唱ページに載せず、音楽制作の歌（演奏）に載る。人数は歌手の行の人とキャラクターの行の声優を合わせて数える。歌唱系の役職（歌・コーラス・台詞）は役職詳細ページを持たず、役職リンクはこのページを指す（`PathUtil.IsSingerRole`）。旧 `/creators/roles/vocals/`・`/creators/roles/backing_vocals/` は転送表でここへ 301。最後に年表タブ（参加の移り変わりの線表。下記）を置く |
| `/creators/voice-cast/` | 声の出演一覧。1 行＝(声優 × シリーズ × キャラ) の粒度。キャラクター順（既定・シリーズ別セクション）/ 五十音順 / 初出演順（シリーズ別セクション）/ 出演回数順 / クレジット役柄数順 の 5 タブと、最後に年表タブ（出演の移り変わりの線表。下記）。キャラクター順と初出演順の行の声優の名前は、その作品で最初にクレジットされた名義で出し、今の名乗りと違うときは後ろに今の名乗りを小さく添える（ほかのタブは今の名乗り）。クレジット役柄数順は声優 1 人 = 1 行で、クレジットされた役柄（キャラ）の数を TV シリーズの話の役柄（📺）・映画の役柄（🎥）・オトナシリーズの話の役柄（🌙）に分けて「N役」の札で出し、TV の役柄の数の多い順に並べる（件数での並べ替えは出演回数順とは別のボタン）。TV・映画・オトナシリーズのクレジットを合わせて載せ、各タブの行に出演の話数・本数を 📺・🎥・🌙 の札で出す（キャラクター順はそのキャラの出演、ほかのタブはその声優の通算）。見せる種類は「📺 TV / 🎥 映画 / 🌙 オトナ」のボタンで切り替える（下記「TV・映画・オトナの出し分け」。段の並びは左から「プリキュアを演じた方のみ」・出し分けのボタン・件数の並べ替えボタン）。年表はオトナシリーズの話を藍の帯で描き、🌙 だけを入れているときはオトナシリーズの作品ごとの帯の線表に切り替える。タブの下の段の「プリキュアを演じた方のみ」スイッチは全タブに効き、プリキュアのマスタ（`precures`）に入っているキャラを演じたことがある方の行（その方が演じたほかのキャラの行も含む）とそのセクションだけを出す（行の `data-precure-cast`・ルートの `data-precure-only`。? の吹き出しで範囲を説明）。入れている間は年表の「主な方のみ」を切って触れなくし（外すと元に戻す）、年表の行をプリキュアのマスタの順（`precure_id` 順。行の `--rtl-precure-order`）に並べ直す。状態は URL の `#precure=1` に残す |
| `/creators/otona/staff/` `/creators/otona/voice-cast/` `/creators/otona/roles/{role_code}/` | 以前の、オトナシリーズだけのスタッフ一覧・声の出演一覧・役職のページ。TV・映画と合わせた上の 3 種類のページに一本化したので、ページは作らず、同じ役割のページ（`/creators/staff/`・`/creators/voice-cast/`・`/creators/roles/{role_code}/`）へ 301 で転送する（`EntityUrlRegistry` が転送表に載せる。役職のページは、オトナシリーズのクレジットに出る役職のうち役職詳細を持つものの分）。オトナシリーズの作品のクレジットの役職名、作品のページのメインスタッフの表とエピソード一覧の各行の札・各話のページのスタッフの札、人物・企業のページの役職の見出しは、役職詳細（声の出演は `/creators/voice-cast/`）へリンクする |
| `/people/{名前}/` `/companies/{名前}/` | 人物・企業/団体の個別詳細（直リンク用）。URL は人物は表示名義、企業/団体はマスタの正式名から作る（下記「詳細ページの URL」）。人物の基本情報には初参加の話（本編クレジット・声の出演のいちばん早い話）を出す。人物・企業/団体とも、基本情報の下には年表の開閉の枠（ふだんは閉じる）を置く（ユニット詳細・キャラクター詳細にも同じ枠を置く。ユニットの行はユニットの名義で関わった役職、キャラクターの行は声の出演を演じた声優ごとと、キャラの名義で歌った歌の役職）。閉じた状態は参加の期間・役職と役柄の行の数と、すべての参加を 1 本にまとめた帯、開くと行ごとの線表（年表タブと同じ描き方と吹き出し）。行は本編クレジットの役職（声の出演を除く）・声の出演の演じたキャラ・音楽の役職（作詞・作曲・編曲・歌唱・演奏など。歌・劇伴・盤のクレジットを役職ごとにまとめる）で、企業・団体は本編クレジットの役職と、会社そのものが載った盤の音楽クレジットの役職。最初の参加の早い順に並べ、役職は札、役柄は星の印で見分ける。スピンオフの話は本線の TV の話と別の藍の帯で描く。横軸はその人の参加のある期間だけで、参加の無い TV シリーズの帯は詰めて、続かない帯のあいだに切れ目（≈）を置く（`CreditTimelineBuilder`・`RoleTimelineBuilder.ForParticipation`・`_credit-timeline.sbn`）。クレジットの見出し・名義・役職（企業はメンバー履歴も）の横に担当量の札を出す（📺＝TV の話数、🎥＝映画の本数、🌙＝オトナシリーズ（種別 OTONA）の話数。それ以外のスピンオフ（ショート・スピンオフ）は作品の行にだけ出し、札には数えない）。人物詳細の meta description の声の出演は、題の括弧と同じ役を「キャラ名役（2004年『作品』）」の形で言い、ほかにも役があれば「ほか 1 役」、役は 1 つでほかの作品にも出ていれば「ほか 9 作品」と、残りの数を添える（役はキャラクター単位で数え、同じキャラクターの別の名前を 2 役に数えない）。題の括弧・説明文・OGP カードの透かしに出す役は、上から順に比べて選ぶ（`PersonsGenerator.TopVoiceRole`）：プリキュアの役（プリキュアの台帳にいるか、種別 PRECURE）は何より先 → 名前のある役を 1 つでも持つ人は名前のある役の中から（個別ページのあるキャラクターの役と、ふつうの言葉でない役名。「女性」「街の人々」「生徒」のようなふつうの言葉の役は `GenericRoleName` が見分ける）→ 点の高い役（点＝出た量×種類の重み。出た量は TV の話数と、映画 1 本を TV の 3 話として数えたものの和。重みは仲間 1.6・敵 1.0・とりまく人々 0.8・個別ページの無い映画の役 0.3）→ 点が同じなら種類の序列（仲間・敵・とりまく人々の順）→ 担当量の多い作品の、最初にクレジットされた役。役職の行の作品は、1 作品で関わった話が 3 話以下なら「原画（2026年『名探偵プリキュア！』第41話）」のように話数を添える（4 話以上と映画は作品名だけ）。人物詳細の meta description の項目は、仕事の重さの順に並べる：主な役職（その作品のメインスタッフか、オープニングにクレジットされる役職）→ プリキュアの役・妖精の役（選んだ役が、プリキュアの台帳にいるか、種別 PRECURE・ALLY のキャラクター）→ 本人の名義で歌った本線の TV シリーズの各話のオープニング主題歌（「OP 主題歌（2018年『作品』）」）→ 同じくエンディング主題歌（「ED 主題歌（2007年『作品』、2017年『作品』ほか）」。作品は使われた話数の多い順に 2 作まで）→ ほかの声の役 → 主でない役職。役職どうしは役職の表示順。1 回きりの仕事（声の役と主でない役職のうち、映画 1 本だけ・1 話だけのもの）は、もっと重い仕事がある人では出さない。プリキュアの役は「キュアブラック・美墨なぎさ役」（変身後の名前・変身前の名前）の形で言う。音楽の区分ごとの曲数は、本編のクレジットが無い人と、歌った人で各話の主題歌が無い人に出す。区分は作詞・作曲・編曲を先に（演奏・レコーディング・音盤製作より重い仕事）、ほかは件数の多い順に並べ、作詞・作曲・編曲の区分は、その人がした役職だけを曲の多い順につないだ名前で言う（「作曲・編曲：歌 2 曲」。曲の役職が無ければ劇伴でした役職）。人物詳細の題（`<title>`・og:title・twitter:title）は、見分けの添え書きの無い名前の後ろに「何をした人か」を括弧で 1 つだけ添える（`PersonsGenerator.BuildPersonTitleNote`。「佐藤 元（アニメーター）」「佐藤 元（小松崎純一役）」。添え書きは見出しと URL にだけ出し、括弧の中身が無い人だけ題にも出す）。括弧の中身は、上から順に当てはめて最初に当たったもの：主な役職のある人と、主でない役職だけの人は、説明文の頭と同じ役職（作画の役職〔原画・第二原画・動画・作画監督など〕は「アニメーター」。デジタル彩色・CG の役職はそのまま）、歌った人は「歌」（声の出演があり、選んだ役がプリキュアか個別ページを持つキャラクターなら「キュアソード・剣崎真琴役 / 歌」）、声の出演の人は説明文と同じ役（「コロン役」）、音楽のクレジットだけの人は曲でいちばん多い役職（「作詞」。曲の役職が無ければ、作詞・作曲・編曲を先にした区分）、ぷちきゅあだけの人はぷちきゅあでの役職。「ほか」は付けず、括弧の中身は縮めない。題の括弧・説明文の頭・OGP カードの透かしは同じ役・役職を出し、カードの見出しも題と同じく添え書きの無い名前にする（透かしで見分けが付く）。本編の役職も曲の項目も無い人のカードは、盤の音楽クレジットの役職ごとに関わった曲・劇伴・盤を並べた項目（「トロンボーン　『作品』劇伴「曲名」…」）と、いちばん早い盤の初参加を出す（それも無ければ、劇伴が使った曲の役職やぷちきゅあの役職）。歌った人かどうかは、題の括弧・説明文・OGP カードで同じ判定を使う（`PersonsGenerator.IsSinger`）：本人の名義で歌った録音があり（コーラスとキャラクターの名義の歌は除く）、主な役職が無い人。声の出演のある人は、本人の名義が録音の歌唱者の行に直に載っているときだけ（キャストのユニットのメンバーとしてキャラクターの歌を歌っただけの声優は、歌った人に数えない） |
| `/units/{名前}/` | ユニット詳細。ユニット名義（`person_aliases` に 1 行だけあり、人物の行を持たない名義）のうち、メンバーの登録（`person_alias_members`）があるか、歌唱者の行の名義そのもの（主名義・「/」で並べる相方）に使われたものが持つ。URL は名義の表記から作る（下記「詳細ページの URL」）。基本情報にメンバー（人物は人物詳細へ、キャラクターは「(CV: 声優)」つきでキャラクター詳細へリンク）と備考、本文に人物詳細と同じ「音楽クレジット」の節（テンプレートの部品 `_music-credits.sbn` を共用。ユニットの名義で関わった歌唱・コーラス・作詞・作曲・編曲・演奏など）を置く。パンくずは、歌唱者として参加したユニットは「歴代クリエイター › 歴代プリキュア歌唱」の下、それ以外（編曲・演奏だけのユニット）は「歴代クリエイター」の下。JSON-LD は `MusicGroup`。サイト内でユニット名義を出す所（主題歌欄・楽曲詳細・商品詳細のトラック・クレジットなど、名義をリンクにする所）は、この詳細ページへリンクする（`StaffNameLinkResolver`）。検索にも区分「ユニット」で載る |
| `/precures/` | プリキュア一覧。初登場順（既定。紐付くシリーズのうち放送開始の最も早いシリーズごとのセクション、見出しは「シリーズ名（年）」）/ 登場回数順 の 2 タブ。各行に登場話数（📺）・登場本数（🎥）・オトナシリーズの登場話数（🌙）のバッジを付ける（キャラクター一覧と同じ数え方。登場回数順はこの 3 つの合計で並べる）。構造化データに ItemList（一覧の並びで、個別のページの URL と名前）を置く。 |
| `/characters/` | キャラクター一覧。初登場順（既定。所属シリーズ → 種別のセクション）/ 登場回数順（個別ページを持つキャラを 1 リストに。登場話数（📺）・登場本数（🎥）・オトナシリーズの登場話数（🌙）の合計で並べる）の 2 タブ。所属シリーズは声の出演で最初に登場した作品（放送・公開の始まりがいちばん早い作品）。ただし次の 2 つの形のキャラは本来の作品を所属にして種別のセクションにはそちらで並べ、顔を出した TV シリーズの欄には末尾の小見出しにも並べる（個別ページを持つキャラだけ。見出しの人数には数えない。`CharacterHomeResolver`）。「最終話バトンタッチ」は、最初に登場した作品が TV シリーズで、その作品での登場が最終話の 1 話だけ、かつ次に始まる TV シリーズの第 1 話に登場しているキャラで、次の TV シリーズを所属にする。「映画タイアップ」は、最初に登場した作品が TV シリーズで、その作品での登場が 1 話だけ、かつその回の放送の前後 42 日以内に公開された映画（種別 `MOVIE`）に登場しているキャラで、その映画を所属にする。本来の作品の側のクレジット（次の TV シリーズの第 1 話・映画）が入るまでは、顔を出した TV シリーズのキャラとして並ぶ。単発キャラの置き場・名前が衝突したときに URL へ添える出身作品・OGP カードの透かしの作品名も、同じ決め方にする（キャラクター詳細の「初登場」は顔を出した回のまま）。本編に登場しない（声の出演のクレジットが無い）キャラは、家族関係でつながるキャラの所属シリーズ（複数あれば始まりがいちばん早い作品）の欄の末尾に、小見出し「本編未登場」で並べる（見出しの人数には数える）。つながるキャラの所属シリーズも決まらないキャラだけが、末尾の「その他（未登場）」に残る。個別ページを持たないキャラは、作品ごとに小見出し「その他」の「その他のキャラクター」の 1 行（人数つき）にまとめる。ただし、まとめずに種別ごとの欄へ並べたときに増える一覧の行数（1 行を 3 人として数える。すでにある種別は列に足した分の行、新しい種別は小見出しと行）が、「その他」のブロックの 2 行以下の作品は、まとめずにそのキャラの名前を種別ごとの欄へ並べる（個別ページを持たないのでリンクは付けない）。構造化データに ItemList（一覧の並びで、個別のページの URL と名前）を置く。 |
| `/characters/{名前}/` | キャラクター詳細。個別ページの印（`characters.has_own_page = 1`）の立ったキャラだけが持つ。声の出演履歴はシリーズごとに、同じ声優（連名なら同じ組み合わせ）で演じた話ごとに行を分け、担当話数の範囲を添える（声優が途中で交代したキャラは交代前後が別の行になる）。声優の名前は、クレジットの名義が今の名乗りと違えば後ろに今の名乗りを小さく添え（`AliasNote`）、名前の途中で折らない。作品ごとに、行の後ろへ開閉の一覧「登場した回（N 話）」を置き、その作品で演じた話を 1 話 1 行で「第12話「題」 2004.4.18」と出す（各話のページへのリンク。声優の組をまたいで話の順。放送日はエピソード一覧と同じ放送日。サブタイトルの解禁前の回はエピソード一覧と同じ部品でぼかす。映画とシリーズ全体のクレジットだけの作品には置かない）。基本情報には初登場の話（声の出演のクレジットのいちばん早い話）を出す。初登場・初参加は `Pipeline/FirstAppearanceResolver` で求め、クレジットの収録範囲（`CreditCoverageEpisode` の放送日時まで）に入るものだけを出す（範囲より後はまだ入っていない作品にもっと早い登場がありうるため）。meta description は「種別（2004年『作品』、2005年『作品』ほか）。声：声優名」。末尾に登場の数を「。TV 計 36 話・映画 計 3 本・オトナ 計 2 話に登場」の形で添える（数え方はキャラクター一覧の件数の札と同じ `CharacterAppearanceCounter`。0 の種類は書かない。「計」は作品の第 N 話と読まれないため）。声の出演のクレジットが無いキャラクターは、種別の後ろに家族関係を上から 2 人まで「続柄：名前」で添え、1 人目にはその家族が声の出演で最初に登場した作品を付ける。ページの題は「キャラ名(CV:声優)」（声優は 2 名まで、3 名以上は「ほか」）で、敵（`VILLAIN`）は括弧の頭に初めて出た作品名を入れる（「ザケンナー(ふたりはプリキュア・CV:上別府 仁資、滝 知史)」） |
| `/characters/guests/{slug}/` | その他のキャラクター。個別ページを持たないキャラ（`has_own_page = 0`）を、最初に登場したシリーズのページに登場話ごとに声優とあわせて一覧する。声優は、クレジットの名義が今の名乗りと違えば後ろに今の名乗りを小さく添え、名前の途中で折らない。 |
| `/bgms/` | 劇伴一覧。劇伴データを持つ作品を 1 作品 1 カードで並べ、曲数・バージョン数とスタッフを出す。スタッフの右に、録音の回ごとの日付とスタジオ（`bgm_sessions.caption`。記録のある回だけ）を「録音」の札つきで並べる。放送期間・公開日は出さない。スタッフは本編クレジットの「音楽」（各話にクレジットが付く作品は 1 話の OP、映画などは作品のクレジット）が入っていれば、その担当者をクレジット順に [音楽] で出す。入っていなければ劇伴データ（`bgm_cue_credits`、無ければ `bgm_cues` の作曲者・編曲者の文字）から、作曲・編曲ごとに担当割合 20% 以上の人を多い順に出す |

本編クレジットの役職詳細・声の出演一覧・歌唱一覧・作詞作曲編曲の役職詳細・音楽の役職詳細（演奏など。タブは初担当順 / 参加数順）には、いまあるタブの最後に「年表」タブを置き、担当・出演・参加の移り変わりの線表を出す（組み立ては `RoleTimelineBuilder`、決まりはページごとの `RoleTimelineRules`、歌・劇伴・盤の日付は `MusicTimelineDates`、テンプレは共通の年表パネルの中身 `_role-timeline.sbn` を引数なしで include、内訳は `wwwroot/assets/role-timeline.js`）。
- 横軸は最初の TV シリーズの放送開始から、クレジットを収録した最新の TV の話（サイト共通の「〜時点」と同じ話）の放送枠の終わりまで（それより後に公開された映画のクレジットがあればその公開日まで）。歌唱・作詞作曲編曲や音楽の役職詳細は、そのページの最後の歌・劇伴・盤まで伸ばす。TV シリーズ（`kind_code = 'TV'`）1 作を 1 本の帯にして交互に薄く塗り、帯の左端に放送開始年の目盛り（シリーズ詳細へのリンク、title にシリーズの正式タイトル）を置く。帯が 10 を超えると狭い画面（768px 以下）で、22 を超えると常に、目盛りの年を毎年下 2 桁（04 05 …）で出す（640px 以下では文字を 10px に詰める）。幅の足りない軸の右端の帯（収録が始まったばかりのシリーズ）は文字を出さない。
- 参加（TV の 1 話・映画 1 本・歌 1 曲・劇伴の録音回 1 回・盤 1 点。TV は放送日、映画は公開日、歌は録音が初めて収められた盤の発売日（曲に付いたクレジットは曲の録音のうち最も早い日。盤に無い録音は出典シリーズの開始日）、劇伴はその録音回の曲が初めて収められた盤の発売日（盤に無い回はシリーズの開始日）、盤は発売日。削除済みの盤・商品は数えない）を日付順に並べ、隣り合う参加の差が決まった日数以内なら「続けて参加した期間」としてつなぐ（描き方だけの決まり）。主な方として初めから見せる行の決まりはページごとに決める。「1 年間に 4 回」は、どこでもよい連続する 52 週（364 日）のあいだに参加（TV の話数・映画の本数）が 4 件以上あること（シリーズや暦年の区切りによらず、期間をずらして数える）。
  - 役職詳細：役職を問わずオープニングのクレジット（TV・映画とも。時期は問わない）に出たことがあるもの（メインスタッフ）と、その役職を 1 年間に 4 回以上担当したもの（続けて担当した期間は 13 週（91 日）以内の間隔でつなぐ）と、その役職を映画で通算 3 本以上担当したもの（`RoleTimelineRules.MinMovies`。映画は年に 1〜2 本しかなく 1 年間に 4 回に届かないため）。行は人物・企業/団体で、名前は担当回数順タブと同じ表記（人物は表示名義、企業は最後に使われた屋号）。条件の説明はどの役職でも同じ（登録状況や役職によって出し分けない。演出助手などもいずれオープニングに出ることがあるため）
  - 声の出演：1 年間に 4 回以上出演した声優（続けて出演した期間は 4 週（28 日）以内の間隔でつなぐ）。行は声優（表示名義）で、内訳ではシリーズごとに演じたキャラを 3 役まで添える（それより多ければ「ほか」）。
  - 歌唱：一覧に載る歌手・キャラクターの行をすべて載せる（期間は 13 週以内の間隔でつなぐ）。キャラクターの行は一覧と同じ名義（変身するキャラは「変身前 / 変身後」）で、内訳に「CV: 声優」を添える。スイッチは出さない。行は一覧と同じ `data-entity-type`（singer / character）を持ち、タブの下の絞り込み（すべて / 歌手のみ / キャラクターのみ）が年表タブの行にも効く（役職詳細の個人のみ / 団体のみも同じ）。
  - 作詞・作曲・編曲の役職詳細：1 年間に 2 曲以上担当した人物（曲は初めて盤に収められた日で数える。細線は 13 週以内の間隔でつなぐ）。
  - 音楽の役職詳細（演奏など）：一覧に載る人物・団体をすべて載せる（細線は 13 週以内の間隔でつなぐ）。スイッチは出さない
- 描ける参加のある候補はすべて行として HTML に出す。役職詳細・声の出演・作詞作曲編曲で候補が 10 を超えるページ（`RoleTimelineRules.ShowAllUpTo`）は、決まり（メインスタッフ・1年間4回以上・1年間2曲以上）に当たる行を「主な方」とし、それが 10 に満たなければ残りから参加の多い順（TV の話数・映画の本数・曲数。同じ数なら最初の参加の早い順 → その話のクレジットで先に出ている順）に 10 まで補う。凡例の行の右端に「主な方のみ」のスイッチ（初めは入）と「主な方の数 / 全員の数」（個人のみ / 団体のみの絞り込みで隠れている行は数えない）を置き、入っている間は主な方でない行（`rtl-row-extra`）を隠し、切ると本来の並びの位置に出す。スイッチの横の「?」はマウスを載せる・タップする・フォーカスすると主な方の条件の吹き出し（`RoleTimelineRules.FilterTip`）を出す。候補が 10 以下のページはスイッチを出さず全員を見せる。人物・企業詳細の OGP カードの年表は、年表に主な方として載った人物・団体にだけ出す（`BuildContext.SiteTimelineEntityUrls`）。
- 役職詳細の年表は、「すべて」を見せているとき、その役職を会社の所属としてクレジットされたことのある人物（所属屋号付きのエントリと、先頭企業ブロックの配下のエントリ。企業側の Member 関与）を、会社の行のすぐ下にまとめる（`CreatorsGenerator.BuildMemberOf` → `RoleTimelineEntity.GroupKey` / `MemberOf`）。2 社以上に所属したことがある人は、その役職での所属の回数が多い会社（同じ数なら先にクレジットされた会社）に入れる。事業の引き継ぎ（`company_relations` の SUCCESSOR。分社化・会社分割など）でつながった会社は 1 つの系譜として扱う（`CreatorsGenerator.BuildCompanyLineages`。系譜の鍵は系譜の中で最も小さい company_id の会社の鍵）。系譜の会社の行は系譜で最初に参加した会社の位置に並べ（2 つ目からの行は `rtl-row-group-succ` で上の区切り線を引かない）、所属の人はその下にまとめる。所属先は系譜の会社の所属の回数を合わせて決め、系譜の中の会社の所属線は実線で引く。系譜の最初の会社の所属線はふだんの色、2 つ目からの会社の所属線は会社ごとの色（ページの上から順に割り当てる。`--aff-c`）で引き、会社の行の名前に同じ色の下線（`rtl-name-aff`）を引いて、凡例に「所属：会社名」の線の見本（`rtl-key-aff`）を足す。違う会社の所属線が同じ時期に重なるときは、後から始まる線を 3px ずつ上の段に引く（`--aff-lane`）。後継の会社の行の内訳には「前身（会社分割）：朝日放送」の形で前身を添える（`data-sub`）。個人・団体で絞り込んだときも系譜の会社は並べて置き、「主な方のみ」では系譜の会社か所属の人のどれかが主な方なら系譜の会社の行をすべて見せる。会社の外（会社と、どこにも所属していない人）は通常の並びのままで、会社の中も通常の並びの順。まとめた行は名前の欄に地色を敷き、会社の行の上に区切り線、所属の人は字下げして左に縦線を引く（`rtl-row-group-head` / `rtl-row-member`）。個人のみ・団体のみで絞り込んだときは、行の `--rtl-flat`（まとめる前の並びの位置）を CSS の `order` に使って通常の並びに戻し、字下げもしない。「主な方のみ」が入っているとき、所属の人に主な方がいれば会社の行も主な方にする（見出しの会社の無いまま所属の人を見せない）。所属の人の行は、帯の下に会社の所属としてクレジットされていた期間の細い線（所属線 `rtl-aff`）を引く。会社ごとに所属の担当（TV の話・映画）を日付順に並べ、続けて担当した期間と同じ 13 週以内の間隔ならつなぐ（映画の個人名だけのクレジットのように所属の出ていない回が挟まっても切れない）。まとめた会社の線は実線、ほかの会社に所属していた期間は点線（`rtl-aff-other`）で、抜けた時期は線が途切れ、移った時期は実線と点線が入れ替わって見える。内訳には「所属：会社名（期間）」を会社ごとに 1 行添える（`RoleTimelineEntity.Affiliations` → `RoleTimelineRow.AffiliationText`、行の `data-aff`）。
- 役職詳細・声の出演の年表の行は、「📺 TV / 🎥 映画 / 🌙 オトナ」のボタン（下記「TV・映画・オトナの出し分け」）で入っている種類の担当を描いた行だけを出し、切っている種類の帯・点と凡例の項目も隠す。両方ある方はどちらを入れても出す。行の `data-wk`（その行に本線の TV の話・映画・オトナシリーズの話を描いたか。関連する役職の担当は数えない）で決める（site.css）。細線（続けて担当した期間）と所属線は種類をまたいで引くので、1 つでも切ったら隠す。会社の行は、「すべて」のときは所属の人に見える行があれば見出しとして残し（`data-wk-zone`）、個人・団体で絞り込んだときは自分の担当だけで決める。「主な方 / 全員」の数は、隠れている行を数えない。行の並びと「主な方」の判定は、TV・映画・オトナシリーズを通して決める（ボタンを切っても変えない）。オトナシリーズの担当がある役職・声の出演は、線表をもう 1 つ持つ（`RoleTimelineBuilder.ForSeriesBands`。横軸はクレジットを収録したオトナシリーズの作品 1 本ずつの帯で、載るのはオトナシリーズに参加した方だけ）。🌙 だけを入れているあいだは、年度の帯の線表の代わりにこちらを出す（`.wk-timeline-all` / `.wk-timeline-otona`）。オトナシリーズだけの役職は、この線表だけを出す。
- 載せた行には単発の参加も含めてすべての参加を描く。並びは最初の参加の日付の早い順。同じ日に始めた行は、団体を先に置き、その中で最後の参加の日付の早い順（最初に抜けた順）。それも同じなら、役職詳細・声の出演はその話のクレジットで上に出ている順（初めてクレジットされた位置）、歌唱は初参加の録音と歌手 → キャラクターの順、作詞・作曲・編曲は初参加の録音、音楽の役職詳細は最初の担当先の日付 → 名前。人物と企業/団体、歌手とキャラクターは分けずに 1 つの並びにする（行頭のアイコンで区別）。
- 描くものは、続けて参加した期間（2 件以上つながったもの）の細線、TV の話の帯（同じシリーズで話数が続く間はひと続き。1 話は放送日から 7 日の幅）、映画の点（公開日）、歌の点（同じ日に出た曲は 1 つ）、劇伴の点、盤の四角（同じ日のものは 1 つ）。色は件数バッジにそろえ、TV は青、映画は橙、歌は紫、劇伴は緑。盤は濃い青の四角で、形でも区別する。
- 年表タブには凡例（とスイッチ）のあとに目盛り付きの線表を出し、目盛りの段はスクロールしても上に残る。行にマウスを載せると（スマホは帯をタップすると）参加期間（「2004年2月〜2005年1月」）と作品ごとの参加（「📺 シリーズ名 #1～49」「🎥 映画名」「🎵 2004年 曲名、曲名」「🎼 2004年 作品名（録音回）」「💿 2004年 商品名」）を出す。狭い画面（640px 以下）では名前を帯の上の行に置き、帯を表示幅いっぱいに使う。
- 載せる行が無いページには年表タブを出さない。
- 役職詳細の年表には、ページの役職と関連（`role_relations`。下記）でつながった役職の担当も重ねる（`RoleRelationIndex.LaneOf`）。関連の種類は、同じ段の役職（並列。演出に対する絵コンテ・助監督）、手前の段の役職（前段階。演出に対する演出助手）、次の段の役職（後段階。演出に対するシリーズディレクター・監督）の 3 つ。前段階・後段階は隣の段だけでなく、段階をたどって届く先の段すべて（演出助手のページにはシリーズディレクター・監督も、動画のページには原画から作画監督・キャラクターデザインまでも重ねる）。色は役職ごとで、種類ごとの色相（前段階が若葉、並列がティール、後段階が藤色）を基準に、同じ種類の役職どうしは役職マスタの表示順に色相を 36°（種類ごとの振れ幅は 72° まで）ずつ回して分ける（`RoleTimelineBuilder.AssignRelatedColors`。いずれも主の青より淡い）。TV の話は主の帯の下に細い帯で、映画は白抜きの輪で描く。主の帯と同じ回は隠れ、主の役職の無い回（絵コンテだけを担当した回など）だけが見える。凡例は役職ごとに 1 項目で、色の見本と役職名（役職詳細へのリンク）を出す（見本の形は、TV の話があれば帯、映画があれば輪、両方あれば並べる）。内訳には主の担当の後ろに「〔絵コンテ〕📺 シリーズ名 #…」の形で役職ごとの担当を足す。関連する役職の担当は、載せる行・主な方の判定・並び・続けて担当した期間には使わない。サイトには「前段階」「並列」「後段階」の語を出さない。

タブと並べ替えボタンのラベル末尾の「順」（「初参加順」「担当回数順」など）は `<span class="tab-sfx">` で包み、768px 以下の幅では隠して「初参加」「担当回数」と短く見せる。

件数バッジを付けた 1 本の並びのリスト（スタッフ一覧の役職順・参加回数順、役職詳細・声の出演・歌唱・歌系の役職詳細の多い順、音楽制作の役職タブと各タブの多い順、音楽の役職詳細の多い順、プリキュア・キャラクター一覧の登場回数順）には、タブとリストの間の段に件数での並べ替えボタンを置く（`wwwroot/assets/count-sort.js`、ボタンは `.count-sort-btn` で `data-count-sort-for` に対象リストの id を書く）。押すたびに、リストにあるバッジの種類（📺・🎥・🎵・💿・人物・団体など）を並び順どおりにたどって「多い順 ⬇ → 少ない順 ⬆」を繰り返し、種類が 2 つ以上あるときは最後に合計で「⬇ → ⬆」、そして最初に戻る。ボタンはバッジと同じ絵文字・色に矢印を添えた形で、合計の段階は本文色の枠。最初は最初の種類の多い順（例：📺⬇）に並べ直した状態から始める（役職順のリストだけは `data-count-sort-initial="none"` で「⇅」＝役職の表示順から始める）。同数の行はもとの並びを保ち、種類ごとの並べ替えではその種類が 0 の行を末尾に置く。スタッフ一覧の参加回数順の少ない順だけは、多い順をそっくり逆にした並びにする（ボタンの `data-count-sort-mirror`。0 の行が先頭に来て、同数の行の順番も逆になる）。シリーズ見出しで区切った一覧（初参加順・初登場順など）には置かない。

**TV・映画・オトナの出し分け**（スタッフ一覧・役職詳細・声の出演一覧。`_work-kind-toggles.sbn`）：タブの下の段に「📺 TV / 🎥 映画 / 🌙 オトナ」のボタンを置く（件数の並べ替えボタンが段の右端で、そのすぐ左）。全タブに効き、ページにある種類が 2 つ以上のときに、ある種類の分だけ出す。開いたときはすべて入っていて、押すたびにその種類を入れたり切ったりする。最後の 1 つは切れない。ページのルートに、入っている種類（`data-wk-on`）・切っている種類（`data-wk-off`）・1 種類だけのときのその種類（`data-wk-only`）を書き、出し分けは site.css が決める。

- 札（📺・🎥・🌙）は入っている種類だけ出す。件数の並べ替え（`count-sort.js`）は、入っている種類だけで段階を組み直す
- 件数の順の一覧（参加回数順・担当回数順・出演回数順・クレジット役柄数順）と年表の行は、参加した種類（`data-wk`）が入っている種類に 1 つも当たらなければ隠す
- 「初めて」で節を分ける一覧（スタッフ一覧の役職順・初参加順、役職詳細の初担当順、声の出演一覧のキャラクター順・初出演順）は、入っている種類の中で初めての作品の節に行を出す。行は参加した種類ごとに 1 つずつ、その種類で初めての作品の節に置いてあり（`data-wk-own`）、それより早い初めてを持つ種類（`data-wk-after`）が 1 つでも入っているあいだは隠す（`CreatorsGenerator.EarlierKinds`）。たとえば TV で初めて担当したあと映画も担当した方は、開いたときは TV の作品の節に、📺 を切ると初めての映画の節に出る。スタッフ一覧の役職順は、映画の組の役職で TV にもあるものを 📺 が入っているあいだ隠し、オトナシリーズの組の役職で TV か映画にもあるものをそれらが入っているあいだ隠す。見える行が無くなった節と組は隠し（`data-wk-empty`）、左のもくじの件数も見える行の数に合わせる
- 人物・企業のページのパンくず（載っている一覧）、誕生日を記念日に出すかの判定、OGP カードの年表の判定は、本編（TV か映画）に参加した方だけで決める（オトナシリーズだけに参加した方は、一覧には載るがこれらには入らない）

タブ・個人と団体の絞り込み・TV・映画・オトナの出し分け・並べ替えの切り替え・年表の「主な方のみ」・`/series/` の区分の ON/OFF の状態は、URL の `#` に残す（`view-state.js`。全ページで読み込む）。形は `#tab=timeline&filter=person&works=tv,movie&main=all` のような `キー=値` の並びで、初期状態の項目は書かず、すべて初期状態なら `#` を付けない（`tab`＝タブの `data-tab`、`filter`＝`data-entity-filter-set`、`works`＝入っている種類（`.wk-toggle` の `data-wk-toggle`）をコンマ区切り（すべて入っていれば書かない）、`sort`＝見えている `.sort-toggle-btn` の `data-sort`、`main=all`＝「主な方のみ」を切った、`hide`＝OFF にした区分の `data-kind-toggle` をコンマ区切り、`precure=1`＝歴代プリキュア声優の「プリキュアを演じた方のみ」を入れた、`csort`＝見えている件数並べ替えボタンの `data-count-sort-state`（`tv-desc`・`tv_movie-asc`・`none` の形。最初の状態 `data-count-sort-default` と同じなら書かない））。開いたときは `#` を読んで該当するボタンを押し（各ページのタブ処理はそのまま使う。本文のスクリプトが揃う DOMContentLoaded を待つ）、操作のたびに `history.replaceState` で書き換える（履歴は増やさない）。サーバーやキャッシュ・検索に別の URL として扱われないよう、クエリ文字列（`?`）ではなく `#` を使う。`#` が `=` を含まない（セクションナビ・ページ内リンクの `#セクションid`）ときは、その要素が隠れたタブの中にあればそのタブを開いてそこへ移る。件数バッジでの並べ替えは、ほかの項目を戻した後に、見えているボタンを状態が合うまで押して戻す（`count-sort.js` の準備とタブの切り替えが済んでから）。

**タブが 1 つ 1 ページの一覧**（スタッフ一覧・声優一覧・音楽制作・原画・背景・動画の役職詳細）：行の多い一覧は全タブを 1 枚の HTML に入れると検索エンジンが読む先頭 2MB を大きく超えるので、タブごとにページを分ける。テンプレートはそのページのタブの中身だけを出し、タブの帯はリンク（`a.tab-btn[data-tab-page]`）にする。見た目と位置はボタンのタブと同じ。

- 既定のタブのページは今までの URL のままで、ほかのタブはその下の URL。声優一覧は `/creators/voice-cast/`（キャラクター別）・`debut/`・`count/`・`charcount/`・`timeline/`、音楽制作は `/creators/music-production/`（役職）・`{一覧タブの Key}/`（`song-writing/` など 5 つ）、役職詳細は `/creators/roles/{role_code}/`（初担当順）・`count/`・`timeline/`。役職詳細でページを分けるのは、原画・背景・動画の 3 つ（`CreatorsGenerator.TabPagedRoleCodes`）だけで、ほかの役職は 1 ページの中でタブを切り替える（テンプレートは `TabUrls` があるときだけリンクの帯を出す）。
- 題はタブの名前を括弧で添える（「歴代プリキュアスタッフ（初参加順）」。既定のタブのページは添えない）。meta description・パンくず・見出し・OGP カードは全ページで同じ。どのページも自分を指す canonical を持ち、サイトマップに載る。
- タブを押して移るとき、`view-state.js` が今の `#` の状態（絞り込みなど。`tab=` は除く）と、タブの帯の画面の中の高さを sessionStorage に預ける。移った先で `#` に戻し、帯が同じ高さに来るようスクロールを合わせる。
- 先読み：ページの `<script type="speculationrules">` で、選ばれていないタブのリンクにマウスを乗せたときに、移る先を先に描いておく（対応するブラウザ）。対応しないブラウザでは乗せた・触れたときに `<link rel="prefetch">` を足す。先に描かれたページは表に出るまで状態の復元を待つ（`document.prerendering`・`prerenderingchange`）。
- 分ける前の URL のタブの指定（`#tab=debut&filter=person`）で開かれたら、そのタブのページへ `location.replace` で移す（残りの状態は引き継ぐ）。別のタブにあるセクションへのリンク（`#debut-3`）は、リンクの `data-tab-anchors`（そのタブのセクションの id の頭）で行き先のタブを決める。
- 行は軽く書く：個人・団体のアイコンはページの先頭の `<svg class="icon-sprite">` の `<symbol>` を `<use>` で使い回す。行を覆う透明なリンクは置かず、名前のリンク（`.row-link`）の `::after` を行いっぱいに敷いて、行のどこを押しても開くようにする。行のマークアップは字下げしない。
- 初参加順・参加回数順はそれぞれ 1 ページに全行を載せる（個人・団体の絞り込み、TV・映画・オトナの切り替え、件数の並べ替えが、そのページの中で全行にかかる）。この 2 ページの HTML は 2MB を超える。
- ページを分けていたときの 2 ページ目からの URL（`/creators/staff/debut/2/`〜`5/`、`/creators/staff/count/2/`・`3/`）は、転送表（`EntityUrlRegistry.RetiredPageRedirects`）でそのタブのページへ送る。
| `/books/` | 書籍索引。発売日順（既定）/ ジャンル別 / シリーズ別 の 3 タブ |
| `/books/{コード}/` | 書籍詳細。書影 → 購入導線（紙 / Kindle）→ 基本情報 → クレジット → 収録シリーズ → 外部リンク。URL は ISBN-13 → 定期刊行物コード → Kindle ASIN → 紙の ASIN の順に最初にあるコード |
| `/stats/` | 統計ランディング。サブタイトル統計・エピソード尺統計・歴代記録の 3 系統 |
| `/fonts/` | フォントのページ。作品ごと（放送開始順、作品名は h2）に、本編に流れる順の場面（オープニング・サブタイトル・エンディング〔時期ごと〕。場面の名前は h3）のカードを並べる。カードは放送の画面を模した見本（16:9 の枠。2006 年までの 4:3 の作品は左右に黒い帯。地は明るさの近い 2 つの灰色〔#9A9A9A・#A8A8A8〕の市松模様〔マス 60px。1920×1080 の画面がちょうど横 32・縦 18 マス〕で、透過の地であることと半透明の光や影の透け具合を見せる）と、その場面で使われた書体（書体のページへのリンク。ルビの書体は親字と違うときだけ、見本を別のウェイトで描く書体は「サンプルは別ウェイトの「○○」で代用（作品中では「△△」）」を添える）。広い画面では見本を左・書体を右にした横長のカード、狭い画面では縦に積む。見本を押すと大きな画像を重ねて出す（`fonts-viewer.js`、`<dialog>`）。本放送だけの行は出さない。末尾に、見本を正規のライセンスの書体で作成した旨と、お借りしたお名前・架空の歌詞についての注意書きを置く（`FontsGenerator`・`FontSampleRequests`・`_fonts-notes.sbn`） |
| `/fonts/{書体名とウェイト}/` | 書体のウェイトごとのページ（URL は書体名とウェイトをつなげた名前。例：`/fonts/ゴナE/`。ウェイトの無い書体は書体名だけ）。見出しの下に、同じ書体名〔`fonts.family_group` があればその名前〕のほかのウェイトのページへのリンクを並べ、書体見本（白地に黒い字の正方形。左上に「愛」、右下に「永」、右上と左下にサブタイトル全話で使われた回数の多い字を 16 字ずつ）、代用の旨、外部リンク（写研アーカイブ・提供元の製品ページ。製品ページのボタンは「書体見本（フォントワークス）」のように提供元を括弧に入れ、代用で描くウェイトは、製品ページが代用の書体のものなので「書体見本（モリサワ・ゴナ DB）」のように代用の書体名を添える）、その書体が使われた場面の見本を並べる。同じ作品の場面のうち、その書体を使う場所が同じで装飾の見た目がほとんど同じもの（`TelopDecoration.LooksLike`）は 1 つにまとめる。OGP カードは右上の透かしに「フォント」、見出しに見本を描いた書体名とウェイト（代用で描く書体は代用の書体。例：ゴナ B のページのカードは「ゴナ DB」。作品で使われた書体名と代用の旨はページの見出しと注意書きに出す）、その右に一回り小さくメーカー名（写研の書体は「写研・モリサワ」。1 行に収まらなければ書体名を長体の書体に切り替える）、その下に書体見本と同じ字をその書体で装飾なしに、仮想ボディどうしが接するように左右いっぱいに並べる（左に「愛」「永」、右にその 4 分の 1 の大きさで、ひらがな・カタカナ・漢字 2 行を 1 行 8 字） |
| `/stats/records/` | 歴代記録。最長・最短・最多・最少の上位を集めた記録集で、本編の尺（アバンタイトル・A / B パートの長短、中 CM の早遅。パート尺統計と同じランキング SQL の上位）、1 話のクレジット（声の出演人数・参加スタッフ数の多い回と少ない回。本線の TV の話の OP・ED のクレジットを、本放送だけの行〔Blu-ray に無い行〕を除いて数える。声の出演は声優の人数で、1 人が何役でも 1 人。スタッフは声の出演を除いた人と会社を合わせた数で、人は別名義をまとめた人物、会社は屋号・ロゴをまとめた会社で 1 と数える。主題歌・挿入歌のクレジット〔曲の作家・歌唱・レーベル・主題歌協力・主題歌プロモーション〕と声の出演に付いた所属の会社は数えない）、スタッフ・声優（脚本・絵コンテ・演出・作画監督を多く担当した人、声の出演が多い声優、クレジットされた役柄が多い声優。本線の TV の話だけを人物単位で数える）、キャラクター（TV シリーズの登場話数・登場作品数。声の出演のクレジットだけで数え、作品数はスピンオフも 1 作品に数え、併映の短編は親映画に含める。添え書きの内訳は、オトナシリーズを「オトナ」、それ以外のスピンオフを「スピンオフ」と分けて数える）の 4 分類。本編の尺と 1 話のクレジットは、同じパートの長い回と短い回（中 CM は早い回と遅い回、1 話のクレジットは多い回と少ない回）を 1 つの枠の左右に並べ、1 位を大きい数字で、2 位・3 位を小さい行で出す。値はどの行も右端にそろえる。スタッフ・声優とキャラクターは、枠を 340px 以上の幅で並べ（本文の幅で 2 列）、数を 1 位に対する棒の長さで比べる。各枠の「もっと見る」は、一覧のその記録に当たるタブと並び（`#tab=` / `csort=`）を開く。順位は同じ値を同じ順位とし 3 位まで（同率は全件）。分類ごとに基準点ラベル（尺はパート情報、1 話のクレジット・スタッフ・キャラクターはクレジットの収録範囲）を出す |
| `/stats/records/{cast\|staff}/{most\|least}/` | 1 話のクレジットの全体の順位（声の出演人数・参加スタッフ数の多い順と少ない順の上位 100 件）。数え方は歴代記録の 1 話のクレジットと同じ。同じ値は同じ順位で、同じ数の話は放送順に並べ、100 位が同点なら全件を載せる。数が 0 の話は載せない。ページの組みはエピソード尺統計の順位のページと同じで、行には数の横棒を添える。パンくずは歴代記録の下 |
| `/articles/` | コラムの一覧。公開日時と最終更新日（`updated`）のうち新しいほうの順にカードで並べ、公開後に書き直した記事を上へ上げる（最終更新日は、コラムの公開と同じその日の 8:30〔日本時間〕として比べる）。書き直した記事のカードには、公開日の後ろに「（2026年11月8日更新）」と添える。OGP カードには、同じ並びの上から 4 本の題名を日付つきで並べる（書き直した記事の日付は最終更新日）。テストビルドでは、まだ公開していない原稿（下書き・日付なし・公開日時が先）のカードに「未公開」の札と点線の枠を付ける |
| `/articles/{slug}/` | コラムの記事。原稿は App.config の `ArticlesContentDir`（コードと別のリポジトリ）に置いた `{slug}.md`（Markdown ＋ 先頭の `title` / `description` / `slug` / `date` / `updated` / `tags` / `draft`）を `ArticlesGenerator` が読む。`date` は公開日時（`2026-10-17T08:30:00+09:00` の形）。`updated` は公開後に書き直した記事の最終更新日（`2026-11-08` の形、日付だけ）で、公開日より後の日付のときだけ、記事の頭の日付の後ろに「（2026年11月8日更新）」と添える。本番ビルドでは `draft: true` の原稿と、`date` がビルド時点より後の原稿を出さない（公開日時を過ぎた後の本番ビルドで出る）。記事の構造化データは Schema.org の `Article`（題・前置き・公開日時〔`date`〕・更新日時〔`updated` の日の 8:30・日本時間。無ければ公開日時〕・書き手〔運営者の祥太。about のページと X〕・発行元〔トップの Organization〕・画像〔その記事の OGP カード〕・記事の URL）。画像は OGP カードを描いた後に `PageRenderer` が足す（`LayoutModel.JsonLdWithOgImage`）。テストビルドでは、書いている途中に読めるよう全部出す。記事の下に「← 前の記事／次の記事 →」のカード（左が古い記事、右が新しい記事。前後は公開日時の順で、書き直しても変わらない。precure.news の記事ページと同じ形）を置く。本文のすぐ後（脚注の前）に「ほかのコラム」の枠を置き、この記事を除いた新しい順の 3 本の題名と公開日、コラムの一覧へのリンクを並べる（ほかに記事が無ければ出さない）。本文には Markdown のほか、precure.news の記事と同じ HTML の部品（動画の埋め込み `<div class="video-embed"><iframe …></div>`・リンクカード `<p class="embed-card"><a …></a></p>`・X の埋め込み `<blockquote class="twitter-tweet">`・`<figure>` と `<figcaption>`）を書ける。プリキュアの話題を離れて統計などの一般の知識を解説するところは、`::: study-note` 〜 `:::` で囲むと「囲み」（`div.study-note`。方眼の点を敷いた淡い青の地）になり、囲みの最初の行に書いた `### 囲みの題` が枠の上辺に載る青い札になる。X の埋め込みがある記事だけ X の読み込みスクリプトを置く。写真は 1 行に単独で `![説明](photo.jpg "キャプション"){.photo}` と書く（キャプションは省ける）。`<figure class="photo">` になり、本文より小さめの幅（最大 520px）で、白い枠を付けて中央に置く。写真をクリックすると画面いっぱいに拡大し、もう一度のクリック・閉じるボタン・Esc で閉じる（`photo-modal.js`。写真がある記事だけ読み込む。JS が動かないときは、リンクで元の画像が開く）。`{.photo}` を付けない画像（図など）は、本文の幅のまま出す。class 名と組みは precure.news の写真と同じ。原稿と同じ名前のフォルダ（`{原稿のファイル名}/`）に置いた図などの素材は、出すコラムについてだけ記事のページと同じ場所（`/articles/{slug}/`）へ写す（`ArticlesGenerator.CopyAssets` → `PageRenderer.CopyPageAsset`。大きさと更新時刻が同じなら写さない）。原稿からは相対パス（`![説明](size-chart.svg)`）で参照する。名前が `.` で始まるファイル・フォルダと、記事のページと重なる `index.html` は写さない。本文のリンクは、外のサイトへのものもサイトの中へのものも、別のタブで開く（組んだ後の HTML に `target="_blank" rel="noopener"` を付ける。原稿は書き換えない。`ArticlesGenerator.OpenLinksInNewTab`）。脚注の参照と戻り、写真の拡大のリンク、原稿で `target` を書いてあるリンクには付けない |

##### 詳細ページの URL（名前・コードベース）

人物・キャラクター・企業/団体・ユニットの詳細ページ URL は通し番号（ID）を使わず、名前から作る。キャラクター・企業/団体はマスタの正式名（`characters.name` / `companies.name`）、ユニットは名義の表記（`person_aliases.name`）、人物は表示名義（① 本名義 `persons.primary_alias_id` → ② いま公開している名義（`published_entity_slugs` で最後に記録したスラッグに当たる名義。大文字小文字だけ違う名義があれば完全に一致するものを選ぶ）→ ③ 最新名義（TV 系シリーズのクレジットで放送日がいちばん新しい回に使われた名義。TV 系のクレジットが無い人物だけ映画系を含めて判定する。複数の人物で共有する共同名義は候補から外す。決め方は `LatestAliasResolver`）の順。どれも無い人物は正式名 `persons.full_name`。`EntityUrlRegistry.DisplayPersonAliasId`）。いったん公開した人物は、クレジットの入力が進んでも名乗りと URL が変わらない。改名した人物の現在の名義を出すなど、名乗りを変えたいときは Catalog の「クレジット系マスタ管理」の人物タブで本名義を指定する（その人物の名義から選ぶ。本名義がその人物の名義でなければビルド警告を出して使わない）。書籍はコードから作る。組み立ては `EntityUrlRegistry`（`CreditInvolvementIndex` 構築直後に 1 度だけ作る台帳）に集約し、`PathUtil.PersonUrl` / `CharacterUrl` / `CompanyUrl` / `UnitUrl` / `BookUrl` とテンプレート関数 `person_url` / `character_url` / `company_url`（ID を渡す）はすべてこの台帳を引く。テンプレートに `/persons/{{ id }}/` のような直書きはしない。

- 名前の整え方（`UrlSlug.FromName`）：NFC 正規化 → 空白の連なりは前後が両方とも全角文字なら詰め、それ以外は `_`（`高橋 任治` → `高橋任治`、`John Smith` → `John_Smith`）→ `` / \ : * ? " < > | # % + { } ^ ` [ ] ~ `` と制御文字は `_` → `_` の連なりを 1 つに畳み、前後の `_` と `.` を落とす（`キュアブラック / 美墨なぎさ` → `キュアブラック_美墨なぎさ`）。数字だけになる名前は旧 ID URL と区別できないため末尾に `_` を足す
- href・canonical・sitemap にはパーセントエンコードした形で書き、出力ファイル（と S3 キー）はデコードした名前で書き出す（`PathUtil.ToOutputFilePath`）。S3 の REST オリジンはパスをデコードしてキーを引くため一致する
- 同じ区分で名前（大文字小文字を区別しない）が衝突したら、キャラクターは全員に出身作品（声の出演で最初に登場した作品の正式タイトル）を添えて `/characters/長老_(ふたりはプリキュア)/` の形で分ける（素の名前で公開済みだった URL は 301 で転送）。それで分けられない組と、人物・企業・書籍の衝突は、ID の若い 1 件が素の名前を持ち、残りに `_2`, `_3` … を付けてビルド警告を出す。付け方は衝突が出た時点で決めて名前側で解消する
- 同姓同名の別人の人物は、見分ける添え書き `persons.disambiguation`（例「声優」「背景美術」。Catalog の「クレジット系マスタ管理」の人物タブの「添え書き」欄）を入れて分ける。添え書きのある人物は、URL と名乗り（人物詳細の見出し・`<title>`・パンくず・OGP カード、検索の表示名、役職詳細・スタッフ一覧・歌系役職詳細・声の出演一覧・年表・歴代記録の行表記）に `渡辺 久美子 (声優)` の形で添え、URL は `/people/渡辺久美子_(声優)/` になる（`EntityUrlRegistry.PersonDisplayLabel`）。素の名前で公開済みだった URL は、公開済みの台帳から 301 で転送される。クレジットの中の名前と、人物詳細の本文・meta description・JSON-LD の名前には添えない。名義との比較（別名義の欄を出すか・別名義の行に本名義を添えるか・クレジットの名義の後ろに今の名乗りを括弧で添えるか）は添え書きの無い名乗り（`PersonDisplayName`）で行い、括弧の中にも添え書きは出さない
- 個別ページを持つかはキャラごとの印 `characters.has_own_page`（Catalog の「クレジット系マスタ管理」のキャラクタータブの「個別ページを持つ」）だけで決める。種別・歌唱・家族関係・登場回数は見ない。印が 0 のキャラ（単発キャラ）は個別ページを持たず、声の出演で最初に登場したシリーズ（開始日 → 話数の順）の `/characters/guests/{slug}/` にまとめ、その話の見出しアンカー（`#ep{話数}`、映画はアンカー無し）にリンクする。声の出演での登場が無いキャラは印にかかわらず個別ページのまま。キャラクター一覧では種別サブセクションに並べず、シリーズごとに「その他」の見出しと「その他のキャラクター」の行 1 つで案内する。新しく作るキャラの既定は 1
- キャラクター詳細の家族関係は、相手のキャラがクレジットに初めて載った順（放送日 → その回のクレジット内の位置。映画はシリーズの開始日）に並べる。クレジットに一度も載っていない家族は後ろに回し、続柄の表示順（`character_relation_kinds.display_order`）→ 関係ごとの表示順（`character_family_relations.display_order`）で並べる
- 最新名義は本編のクレジットで決め、主題歌・挿入歌の作家・歌唱や劇伴の作曲・編曲は、使われた話に紐付いていても見ない。本編のクレジットが 1 件も無い人物（歌手・作家だけの人物）に限り、それらも含めて同じ順で決める
- 人物詳細の見出し（h1・読み・`<title>`・パンくず・OGP・JSON-LD）、検索の表示名、役職詳細・スタッフ一覧・歌系役職詳細の行表記も同じ表示名義で出す。検索の読みには正式名と全名義の表記・読みも持たせ、旧名義や正式名でも引ける。役職詳細・スタッフ一覧の「初参加順」で表示名義と違う名義のまま置いた行には、作品のページのメインスタッフと同じく、名義の後ろにいまの名乗り（表示名義）を小さく添える（人物のみ。TV・映画を問わず、空白・中黒の違いだけのときは添えない。表示名義の行に旧名義を添えることはしない。企業の屋号は雑誌名・部門名など並立する別名義も多いので添えない）
- 人物の URL は本名義を指定すると変わる（まだ公開していない人物は、公開までのあいだ最新名義に合わせて変わる）。キャラの URL はキャラ名を、企業/団体の URL は正式名を、ユニットの URL は名義の表記を変えると変わる。本番デプロイ（`--production --deploy`）が成功したとき（差分なしを含む。dry-run・中止・`--page` のピンポイントモードは除く）に、各人物と、個別ページを持つ各キャラと、各企業/団体と、各ユニットのいまのスラッグを台帳テーブル `published_entity_slugs`（区分 `PERSON` / `CHARACTER` / `COMPANY` / `UNIT`・スラッグ（デコード済み、`utf8mb4_bin` で完全一致）・その URL で公開した人物 `person_id`・キャラ `character_id`・企業 `company_id`・ユニットの名義 `person_alias_id`。どれも `ON UPDATE CASCADE`、区分に応じて 1 つだけを持つ）へ追記する（`INSERT IGNORE`、記録済みの行は変えない）。記録済みのスラッグのうち、いまの URL と違い、かつ同じ区分の別の実体がいまその名前の URL を使っていないものは、転送表に `/people/{旧名}`・`/characters/{旧名}`・`/companies/{旧名}`・`/units/{旧名}` → いまの URL として載せ、旧名の URL を 301 で転送する（名前の衝突は大文字小文字を区別せずに見るが、同じ実体のいまの URL と大文字小文字だけ違う旧 URL はサイトの URL が大文字小文字を区別するので転送する。個別ページを持っていたキャラが単発キャラ扱いに変わったときは、ゲストキャラクターページの登場話へ転送する）。旧名の OGP カード画像（`/og/{区分}/{旧名}.png`）も、いまの URL のカード画像へ 301 で転送する（転送表に同じ行と並べて載せる。CloudFront の Function は `/og/people/`・`/og/characters/`・`/og/companies/`・`/og/units/` の画像の道のりでも転送表を引く）。人物・キャラ・企業を統合するときは、削除の前にこの表の `person_id` / `character_id` / `company_id` も統合先へ付け替える
- 旧 ID URL（`/persons/123/` `/characters/123/` `/companies/123/` `/books/123/`）は 301 で新 URL へ転送する。旧 ID は URL を切り替えた時点で凍結した台帳テーブル `legacy_entity_ids`（区分・旧 ID・いまの実体 ID。実体 ID は `ON UPDATE CASCADE` で振り直しに追従）から引くので、人物・キャラ・企業・書籍の ID を振り直しても旧 URL は元の実体を指し続ける。`FOREIGN_KEY_CHECKS=0` で振り直すスクリプトはこの表も明示的に更新し、実体を統合するときは削除の前に統合先へ付け替える。転送表は毎ビルド作り、サイト出力の `_edge/legacy-redirects.json`（`{"/persons/123": "/people/%E9…/", "/people/旧名": "/people/%E6…/", "/characters/旧名": "/characters/%E6…/", …}`。名前のキーはデコード済み、`LegacyRedirectMapWriter`）に書き出す。本番デプロイは、S3 への反映の後に、この表を CloudFront の KeyValueStore へ差分で同期する（`KeyValueStoreSyncService`。同期先は App.config の `CloudFrontKeyValueStoreArn` で、空なら同期しない。ドライランでは件数だけを出す。同期に失敗したときは警告を出し、サイトの反映は止めない）。同期のたびに KeyValueStore の中身を 50 キーずつ読むのは、前に同期を確かめたときから何かが変わったときだけにする。確かめたときの手元の転送表の印（SHA-256）と、KeyValueStore の ETag（`DescribeKeyValueStore` が返す、中身を書き換えるたびに変わる値）と件数を、出力ディレクトリの隣の `{出力ディレクトリ}.kvs-sync.json` に残し、次の同期では ETag と件数だけを 1 回で問い合わせて、3 つとも同じなら読まずに終える。どれかが違う（表が変わった・KeyValueStore を手で直した）か、控えが無い・読めないときは全部読んで差分を出す。控えを残すのは、全部読んで差分が無かったとき（ドライランでも）と、書き終えたときだけ。KeyValueStore のキーは、最後の区切りより後ろをパーセントエンコードした ASCII の文字列で、名前に濁点・半濁点などがある行は、合成前の形（NFD）のキーも並べて入れる。既定ビヘイビアの viewer-request に関連付けた CloudFront Function（ランタイム cloudfront-js-2.0。コードはリポジトリの外で管理する）が、先頭の区分が persons・people・characters・companies・units・books・creators・bgms・stats の URL についてこの KeyValueStore を引き、キーがあれば 301（`Cache-Control: max-age=3600`）を返し、無ければそのままオリジンへ通す。表の更新はデプロイだけで反映され、関数の作り直しは要らない。同じ Function が、`/_edge/` 配下への外部アクセスを 404 にし、名前ベース URL を `/persons/{名前}/` で公開していた期間の URL を `/people/{名前}/` へ 301 で付け替える（人物の区分名は `/people/`）。転送表を Function のコードに埋め込まないのは、コード上限 10KB に収まらないため。KeyValueStore は CloudFront の定額プランの Pro 以上で使える。デプロイ用の IAM ユーザーには、この KeyValueStore に対する `cloudfront-keyvaluestore:DescribeKeyValueStore`・`ListKeys`・`GetKey`・`UpdateKeys` の権限が要る。転送をやめるときは、Function から KeyValueStore の関連付けを外す
- 劇伴の入っていない作品には劇伴のページ（`/bgms/{作品}/`）が無いので、その URL は作品のページ（`/series/{作品}/`）へ 301 で転送する（転送表は旧 ID URL と同じ `_edge/legacy-redirects.json`。劇伴のページを作る条件は `MusicGenerator` と同じく劇伴が 1 件以上）。
- 外の API（YouTube Data API・Search Console・IndexNow・Amazon の Creators API）への通信は、宛先の住所を IPv6 と IPv4 で交互に並べ、1 つの住所を 5 秒待ってつながらなければ次の住所へ移る（`PrecureDataStars.Data.Net.FallbackHttp`）。手元の IPv6 の経路が通っていなくても IPv4 で届く（.NET の既定のつなぎ方は IPv6 の住所を先に試し続け、要求の時間切れまで IPv4 へ移らない）。
- IndexNow：App.config の `IndexNowKey` に鍵（英数字とハイフンの 8〜128 字。git に入れない）を書くと、ビルドがサイト直下に `{鍵}.txt`（中身は鍵）を書き、本番デプロイの後に、上げたファイルのうちページ（`…/index.html`）の URL を IndexNow（`https://api.indexnow.org/indexnow`。Bing などが受ける）へ送る（`Deploy/IndexNowService`）。送るのは新しく出たページを先に、続けて書き換わったページで、`IndexNowMaxUrls`（既定・最大 10,000）まで。送れなくても警告にとどめ、デプロイの結果は変えない（送るページの一覧を残し、次のデプロイで送り直す）。鍵が空なら何もしない。
- Search Console へのサイトマップの送り直し：App.config の `SearchConsoleKeyFile`（サービスアカウントの鍵の JSON のパス。環境変数を書いてよい）と `SearchConsoleSite`（`sc-domain:precure.tv` のようなプロパティ）を書くと、本番に上げた後、更新日が進んだページが 1 枚以上ある回だけ、Search Console の API でサイトマップ（`{BaseUrl}/sitemap.xml`）を送り直す（`Deploy/SearchConsoleSitemapService`。スコープは `webmasters`。トークンは鍵で作った JWT〔RS256〕を替えて取る）。サービスアカウントにはプロパティの「フル」の権限が要る。結果は「Sitemap 送信 : 成功／失敗（理由）」の 1 行で、`deploy.ps1` がデプロイの記録（`deploy.log`）に写す。送れなくてもデプロイは止めない。どちらかが空なら何もしない。
- 手で送る URL の順番待ちの一覧：App.config の `IndexQueueDirectory`（環境変数を書いてよい）に、検索エンジン（Search Console の URL 検査）へ手で送る URL の一覧 `index-queue.json` を置く（`Deploy/IndexQueue`。git に入れない）。1 件は `url`・`kind`（種類）・`reason`（理由）・`foundAt`（出た日時）・`sentAt`（送った日時。送った人が書く）。本番に上げ終えたデプロイのたびに、新しく出た URL と、段階の上がった各話のページを足す。各話の段階は、1＝サブタイトルが入り解禁済み、2＝クレジットが入った（仮のクレジット〔`episodes.is_provisional_credit`〕、または放送前の正式のクレジット）、3＝放送後で正式のクレジットが入った。本番のビルドが出力の隣（`….index-stages.json`）に控え、上げ終えたときに前の控え（同じフォルダの `index-queue-state.json`）より上がった回を載せる。「第N話」だけの段階では載せず、初めての回は控えるだけ。送っていない同じ URL があれば足さない。並びは送っていないものを「コラム・ニュース → シリーズ → エピソード → 人物・団体・キャラ → 役職（スタッフ一覧・声優一覧など /creators/ の下の一覧を含む） → 盤・曲 → そのほか」の段ごとに出た順、送ったものは後ろ（送った日時の新しい順。90 日を過ぎたら消す）。書くときは鍵のファイル（`index-queue.lock`）で順番を取り、別の名前に書いてから入れ替える。
- ほかの手順（precure.news の公開など）から同じ一覧に足すのは `scripts/index-queue-add.ps1`（同じ並び・同じ重なりの省き）。URL は後ろに空白区切りで並べるか、`-File` に 1 行 1 本で書くか、`-Stdin` を付けて標準入力に流す。`-Kind`（空なら URL から決める）・`-Reason`（既定は「新規」）・`-QueueDirectory`（既定は `%LOCALAPPDATA%\precure-datastars`）。一覧の URL は、日本語を % の形にした URL にそろえて持つ（デプロイが足す行と同じ形。`IndexQueue.NormalizeUrl`）。渡された URL は日本語のままでも % の形でも同じ行として扱い、一覧を読むたびに、そろえて同じになった行（URL と送った日時が同じ）を 1 行にまとめる。URL を渡さずに呼ぶと、今の一覧の形だけをそろえて書き直す。
- `-MarkSent` を付けると、足す代わりに渡した URL の送っていない項目に「送った」の印（`sentAt`。既定は今の時刻、`-SentAt` で日時を指定）を付ける。一覧に送っていない項目が無い URL は、足してから印を付ける。一覧を手で書き換えると本番デプロイと書き合いになるので、印はこの道具で付ける。

トップページの DB 統計ボックスでは人物数と企業・団体数を合算した「クリエイター」1 項目（`DbStats.CreatorsCount` = 人物数＋企業・団体数）として表示し、リンク先は `/creators/` ランディング。

##### クリエイターセクションと役職詳細ページの URL

`CreatorsGenerator` が `/creators/`（ランディング）・`/creators/staff/`（スタッフ一覧）・`/creators/roles/{role_code}/`（役職詳細）・`/creators/voice-cast/`（声の出演一覧）・`/creators/music-production/`（音楽制作一覧）・`/creators/singers/`（歌唱一覧）の 6 種を生成する。作詞・作曲・編曲の役職詳細は `song_credits` を直接集計し（本編に登場しない楽曲の作家も拾う）、パンくずは音楽制作の下に置く。スタッフ一覧・役職詳細・声の出演一覧が集計するのは、レギュラーの TV シリーズと映画（秋映画・春映画・併映の短編。`series.kind_code` が `TV` / `MOVIE` / `SPRING` / `MOVIE_SHORT`）のクレジットだけで、単発のイベント映像（`EVENT`）とスピンオフ（`SPIN-OFF` / `OTONA` / `SHORT`）のクレジットは入れない（範囲は `CreatorListScope`。`CreditInvolvementIndex.RestrictToSeries` で絞った写しを使う）。イベント・スピンオフだけで使う役職は役職詳細ページを持たないので、クレジット・人物・企業/団体のページでは役職名をリンクにしない（`PathUtil.HasRolePage`）。これらのクレジットも作品詳細と人物・企業/団体・キャラクターの詳細には出る。歌唱一覧・音楽制作一覧と作詞・作曲・編曲の役職詳細は楽曲・音楽クレジットを直接集計する作品横断の枠組みなので、作品の種類で絞らない。企業/団体の最新屋号は絞る前の関与から決める。人物・企業/団体は「順位」を持たずタブ（五十音順／初参加順／担当回数順 ほか）での並べ替えのみを提供。スタッフ一覧は人物と企業・団体を 1 リストに混在させ、行ごとに個人/団体バッジで区別、上部トグルで個人のみ・団体のみへ絞り込める（トグルの見た目は音楽制作の並べ替え切り替えとそろえる）。役職詳細ページは `/creators/roles/{role_code}/` 形式。`roles` テーブルは業務コード `role_code`（`varchar(32)`・`utf8mb4_bin`）を PK とし数値サロゲートを持たないため、URL パス上の役職コードは `string.ToLowerInvariant()` で小文字化する（例: `/creators/roles/screenplay/`）。出力先パスと参照リンクは `PathUtil.RoleStatsUrl()` に集約。閲覧者向けに不要な内部コード（役職コード／区分）は表示せず、日本語の役職名のみを出す。人物・企業/団体詳細のパンくずは「ホーム › 歴代クリエイター › {本人が載っている一覧} › 名前」で、一覧は人物ならスタッフ → 声の出演 → 歌唱 → 音楽制作、企業/団体ならスタッフ → 音楽制作の順で最初に載っているもの（どれにも載っていなければ中間の段を置かない）。そのため `CreatorsGenerator` は人物・企業詳細より前に走らせ、各一覧に載せた顔ぶれを `BuildContext.CreatorLists`（`CreatorListMembership`）に残す。役職の系譜（`role_successions`）でまとめた役職は系譜の代表にだけ役職詳細を作り、系譜の別の表記（例：撮影監督 → デジタル撮影監督）へのリンクも代表のページを指す。系譜の表記が 2 つ以上クレジットされている役職詳細には「役職名の変遷」の節を置き、表記ごとに初めてクレジットされた順で、担当数（📺 話・🎥 本）とクレジットされた作品（TV 系は話数の範囲つき）を並べる。担当者の行には、ページの役職名と違う表記でもクレジットされた人にだけ「（デジタル撮影監督 1・撮影監督 1）」のように表記ごとの担当数を添える。

キャラクターを 1 つの名前で指す場面（声の出演一覧の役名＝最も多くクレジットされた名義、歌唱一覧のキャラクターの行、人物詳細の声の出演の役名）では、苗字の無い名義（同じキャラクターの別の名義の末尾と一致する短い名義。例：「志穂」と「久保田 志穂」）をフルネームの名義に置き換えて出し、出す表記がキャラクターの正式名と空白の有無だけ違うときは正式名の表記（「久保田志穂」）にそろえる（`CharacterAliasNames`。データ読み込み直後に Pipeline が 1 度だけ作り `BuildContext.CharacterAliasNames` に置く）。各話のクレジット・盤の表記・キャラクター詳細の名義の一覧など、クレジットされた表記そのものを出す場面では置き換えない。

声の出演一覧は (声優 × シリーズ × キャラ) ごとに 1 行へフラット展開する。1 行の出演話数は当該 (声優 × シリーズ × キャラ) の重複排除済みエピソード数で、シリーズ全体スコープのみのクレジットは話数「—」表示の 1 行として残す。TV の作品の、話が出る前の公式の発表（新作のスタッフ・キャスト）は、作品に付くクレジット（`scope_kind = 'SERIES'`）に入れ、作品に仮の印（`series.is_provisional_credit = 1`）を付ける（作品のページのクレジットの表には出さない）。関与の索引（`CreditInvolvementIndex`）を作った直後に、その作品で同じ人物（名義をまたいでまとめる。声の出演は演じたキャラごと）・同じキャラ・同じ会社に話のクレジットが 1 本でもあれば、その相手の作品に付くクレジットの関与を外す（本編に出た回から、人・キャラごとにクレジットの実績へ切り替わる）。残った関与は話を持たないので、人物・キャラのページ・声優一覧・スタッフ一覧・役職のページに話数なしの「作品と役職（声優なら役名）」の行として出て、作品の数には入り、話・回の数（担当回数・出演回数・「TV 計 N 話に登場」・統計・歴代記録）には入らない。範囲の札は付けない。作品のページのメインスタッフと作品一覧のカードのスタッフには、話のクレジットから出た人の後ろに、作品に付くクレジットの順で範囲なしで並ぶ。順位はサブタイトル統計・エピソード尺統計のみに Wimbledon 形式で用い、人物・企業/団体・声優には用いない。

並べ替えの一貫方針として、五十音順以外のすべてのタブでは「同じ話数内では初めてクレジットされた位置の順」を暗黙の副ソートキーとする。`CreditInvolvementIndex` が、クレジット階層を表示順（同一エピソード内の credit レコードを明示順序カラム `credits.credit_seq` 昇順 → credit_id 昇順で並べ、各 credit 内を card_seq → tier_no → group_no → order_in_group → block_seq → entry_seq）でエピソード単位に走査する過程で、各関与に 0 始まりの出現連番 `Involvement.CreditSeq` を採番する。`credits` テーブルはクレジット階層の最上位で、明示順序カラム `credit_seq`（smallint unsigned, 同一スコープ内 1 始まり, `UNIQUE(series_id,credit_seq)` / `UNIQUE(episode_id,credit_seq)`）を持つ。WinTools のクレジット編集画面にはクレジット一覧の ↑↓ 並べ替えボタンがあり、`CreditsRepository.BulkUpdateSeqAsync` で即時 DB 反映する。新規クレジットの `InsertAsync` は同一スコープ内 `MAX(credit_seq)+1` を自動採番。集計側は (シリーズ放送開始日, シリーズ内話数) が同点になった行・役職を、この最小 `CreditSeq` の昇順で並べる。`roles.display_order` はマスタ管理画面のグリッド表示順を決めるだけの値で、公開サイトの並べ替えには用いない。完全同点（同一話・同一クレジット位置で初出）の場合にのみ内部 `role_code` で安定化する。五十音順タブは読み仮名で並びが完全に一意に定まるためこの副キーは挟まない。キャラクター一覧（`/characters/`）も同方針で、大セクションを所属シリーズ（最早登場シリーズ）単位に束ね、その中を種別（character_kind）サブセクションに分けたうえで、種別内のキャラ配列を読み仮名順ではなく「最も早くクレジットされた位置」順に統一する。各キャラの「登場話数」は全作品横断の集計を TV 系シリーズ（`credit_attach_to='EPISODE'`）の話数「N 話」と映画系シリーズ（`credit_attach_to='SERIES'`）の本数「M 本」に分離表記する。所属シリーズが確定しない（クレジット皆無の）キャラは末尾「その他（未登場）」セクションへ送る。

主題歌・劇伴スタッフ（`song_credits` / `song_recording_singers` / `bgm_cue_credits` 由来）は曲・録音単位のマスタから `episode_theme_songs` 経由でエピソードに紐づくため、それ自体はクレジット階層上の物理位置を持たない。`CreditInvolvementIndex` は階層走査時に THEME_SONG 形式の役職ブロックへ到達した時点の `CreditSeq` を「(エピソード, 親 credit の kind=OP/ED)」をキーに控え、主題歌スタッフへ `theme_kind`（OP/ED/INSERT）に応じてその位置を継承させる（OP 主題歌→OP クレジット内の主題歌ブロック位置、ED→ED、INSERT 等の親 kind 非対応は同エピソード最初の主題歌ブロック位置にフォールバック、主題歌ブロックが階層に無ければクレジット末尾相当）。劇伴は同エピソードの主題歌ブロック位置→末尾相当の順でフォールバック。

人物詳細の本編クレジットは役職ごとの見出しの下に、その役職を初めて担当した回を「初担当 『作品』第N話（放送日）」（映画は「『作品』（公開日公開）」、声の出演は「初出演」）の 1 行で添える（`FirstAppearanceResolver` で役職のグループの中のいちばん早い関与を求め、作品と話はそれぞれのページへリンクする。名義別のセクションでは名義ごとの初担当）。

人物詳細は「本編クレジット」と「音楽クレジット」を別のセクションにする。本編クレジットには本編のクレジット階層に載った関与だけを出し（本編の「音楽」の役職はこちら）、主題歌・挿入歌経由の作家・歌唱と劇伴の作曲・編曲は出さない。音楽クレジットは本編クレジットの「役職 → シリーズの枠」と同じ見た目で、区分（作詞・作曲・編曲 / 歌唱 / コーラスのみ / 演奏等 / レコーディング / 音盤製作。歌唱は歌・台詞で参加した曲、コーラスのみは `song_recording_singers` のコーラスだけの曲、演奏等は `music_credits` の演奏・コーラス等）を見出しにし、その下に関わった先（歌 / 劇伴 / 音盤）の枠を既定で閉じて並べる（開閉ボタンに件数。見出しと区分には件数の札 🎵 曲・🎼 劇伴・💿 盤を付け、`MusicCreditCounting` で歌は録音の単位（作詞・作曲・編曲の曲と曲に付いたクレジットはその曲のすべての録音、歌唱・コーラスはその人が歌った録音、録音に付いたクレジットはその録音。表では「曲」と書く）・劇伴は録音やシリーズの行単位・音盤は盤単位に重複を除いて数える）。枠の中には曲のカード（担当した区分の役職だけをバッジに持つ）・劇伴の作曲・編曲（`bgm_cue_credits` からシリーズごとの曲数つきの行。本編での使用が登録されていれば使用話数のグループも）・音盤の音楽クレジット（`music_credits` の紐付け先ごとの行）を並べる。`music_credits` は本編の関与索引（`CreditInvolvementIndex`）に入れず、エピソード詳細・スタッフ一覧・役職詳細には出ない。楽曲詳細は曲に共通の分を「演奏・レコーディング」欄に、録音ごとの分を各録音の歌唱者・出典の下に、役職バッジ + 名前のユニットを横に流して並べ（ユニットの中では改行しない。`MusicCreditHtml.RenderUnits`）、別名義のクレジットには本名義を括弧で添える（`MusicCreditViewBuilder.PrimaryNameSuffixHtml`）。役職バッジは、その役職の役職詳細（歌唱系の役職は歌唱ページ）へのリンクにする（`PathUtil.MusicRoleBadgeUrl`）。役職詳細を持つ役職は `MusicRolePages` が決め、役職詳細を書く側も同じ決め方を使う。役職詳細を持たない役職と劇伴の作曲・編曲は文字だけで出す。人物詳細・キャラクター詳細の曲と劇伴のカード、人物詳細の音楽クレジットの行、企業詳細の音楽クレジットの役職名、音楽制作一覧の役職バッジもリンクにする。曲と劇伴のカードは、カード全体のリンクを透明に重ね、その上に役職バッジのリンクを置く。オール・インストゥルメンツは、書かれていない楽器を打ち込みと同じ人が受け持ったという意味なので、クレジット欄では楽器の最後の行の後ろに「他」のバッジで置く（楽器は役職の表示順が 2200 番台でオール・インストゥルメンツより前の役職）。楽器の行が 1 つも無いときは、役職名のまま元の位置に置く。人物詳細の音楽クレジットは別名義で参加した分に「〇〇 名義」を添える。劇伴詳細はセッションごとに（既定で閉じた開閉欄）、商品詳細は盤の分を「ディスクスタッフ」セクションに出す。

企業/団体詳細の基本情報の下には「関係のある団体」のセクションを置き、`company_relations` から、その団体から見た前身・後継・所属（親会社・所属先）・傘下（部署・子会社・雑誌など）をファクトタイルで並べて相手の団体へリンクする（期間があれば添える）。関係が無い団体には出さない。

企業/団体詳細も、本編のクレジット・メンバー履歴とは別に「音楽クレジット」のセクションを置く。見た目は本編のクレジット・メンバー履歴とそろえ、見出し・役職・人物に件数の札（🎵 曲・🎼 劇伴・💿 盤）を付け、関わった先（歌 / 劇伴 / 音盤）の枠は既定で閉じて開閉ボタンに件数を添える（歌の行は曲ごとに 1 行で、同じ曲の曲と録音への紐付けは 1 行にまとめる。数は録音で数える）。「この会社のクレジット」は会社そのものが `music_credits` に載った行（録音スタジオ・マスタリング・ストリングスなど）を、役職 → 枠（紐付け先 1 つ = 1 行、正式名と違う屋号なら「〇〇 名義」）で並べる。「所属スタッフのクレジット」は会社の屋号を所属（`affiliation_company_alias_id`、`MusicCreditIndex.ByAffiliationCompanyAlias`）として載った人物を、役職 → 人物（盤に載った名義で人物詳細へリンク）→ 枠の入れ子で並べ、誰を通じて何にクレジットされたかを示す。同じ一覧に同じ題名の盤が並ぶときは品番を添える。本編のクレジットが無く音楽クレジットだけの会社には「まだ登録されていません」の節を出さない。

スタッフ一覧・役職詳細の担当量（話数・本数）は、人物 1 人・企業 1 社の全名義（企業は全屋号とロゴ）を合算する。初参加順タブは名義ごとの行で、各名義をその名義が初めてクレジットされたシリーズのセクションに、その名義の表記で置く（改名・屋号変更があれば、新しい名義が初めて出たシリーズにも改めて並ぶ。数はどの行も全名義の合算）。担当話数（参加話数）が多い順タブは人物・企業ごとに 1 行で、表記は全クレジット（役職・種別を問わない）で最後に使われた名義にする。役職順タブで「映画のみ」とするのは、TV 系シリーズ（`credit_attach_to='EPISODE'`）のクレジットが 1 件も無い役職。

初参加順・キャラクター順・初出演順の各タブは、シリーズごとのセクション（`<section>` ＋シリーズ名見出し、放送開始日昇順）に束ねる。シリーズ名・年は見出しに集約するため、これらのタブを含めすべての表からシリーズ列を撤去する。スタッフ一覧の列構成は、五十音順＝区分／名前／読み／役職／参加話数、初参加順＝シリーズ別セクション＋同上、参加回数順＝同上。役職詳細は五十音順／初参加順（シリーズ別セクション）／担当回数順の 3 タブで、各行は区分／名前／読み／担当話数。声の出演はキャラクター順を筆頭・既定タブ。キャラクター順はキャラクターを主たる単位とし、各シリーズセクション内で「キャラが最初にクレジットされた位置」順にキャラを並べ、同一キャラを複数声優が演じる場合（交代・代役）はその声優行を当該キャラの位置に連続してまとめて表示する。

##### エピソード行レイアウト（一覧系の共通構造）

エピソードを一覧表示する画面は `episodes-index-section` 構造に統一されている。`<section class="episodes-index-section">` → `<h2 class="episodes-index-heading">` → `<ol class="episodes-index-list">` → `<li class="ep-row">` → `.ep-row-main`（`.ep-row-no-date`＝第N話＋放送日の縦積み、`.ep-row-title`、`.staff-badges-row`）の入れ子。対象は `/episodes/`・シリーズ詳細「エピソード一覧」・ホーム「今後の放送予定」「最新エピソード」。サブタイトルは全画面共通の `.ep-row-title`（CSS で `font-weight: 600`）で、`title_rich_html`（ルビ付き HTML）があればそれを優先し、無ければ `title_text` のエスケープ平文を表示。放送日は密表示用の「2024.2.4」形式（`JpDateFormat.DotDate`）。

各行のスタッフの札（`.staff-badges-row`）と、エピソード詳細のスタッフ欄（OGP カードを含む）に出す役職は、作品ごとの表 `series_episode_staff_roles` で決める。行のある役職だけを並び順（`display_order`）の順に出し、行の無い作品には札を出さない（作品の種別ごとの決まりは持たない）。役職は役職コードの完全一致で拾い、その回にその役職の名前があるときだけ札が出る。札の文字は画面の役職の表記（`credit_card_roles.role_label_text`。無ければ役職名）で、同じ役職でも表記の違うものは表記ごとに札を分ける。名前はクレジットの順に並べ、同じ名義（TEXT のエントリは同じ字）は 1 度だけ出す。名前はクレジットされた名義のまま出し、それが今の名乗り（表示名義）と違うときは、作品のページのメインスタッフと同じく後ろに今の名乗りを小さく添える（`AliasNote`。空白・中黒の違いだけのときと共同名義には添えない。OGP カード・meta description・構造化データの名前には添えない）。本放送のみのエントリは数えない。絵コンテと演出が表に両方あり、その回の顔ぶれが同じなら、絵コンテの札の位置に「絵コンテ」「演出」の 2 つの札を並べて名前を 1 回だけ出す（エピソード詳細は「絵コンテ・演出」の 1 行）。札の色は行の色（`badge_color`）から、メインスタッフのバッジと同じ作り方（`RoleBadgeColor`。style 属性で当てる）で作り、OGP カードの役職名も同じ色。リンク先は役職詳細（名前の変わった役職は、まとめたほうの役職のページ）。組み立ては `EpisodeStaffCards.BuildBadges` で、一覧（`SeriesGenerator` が話ごとに組んで `GetEpisodeStaffSummaries()` で渡す）とエピソード詳細で共通。行はエピソード管理アプリ（Episodes）の「シリーズ編集」画面の「エピソードの札」の欄で、「メインスタッフ」の欄と同じように役職を選んで足す・消す・上下に並べ替える・色を選ぶ（役職を選ぶと、ほかの作品でその役職の札にいちばん多く使われている色が入る）。「保存」で作品の行をまとめて置き換える。 札の後ろの名前の並びは `.staff-names` で包み、札と横に並べて、2 行以上になるときも 2 行目から札の右にそろえる（札の下へ回り込ませない）。1 人の名前は途中で折らず（`white-space: nowrap`）、折るのは「、」の後だけで、行の頭に「、」は来ない。名前の後ろに今の名乗りを小さく添えた所は、名前と添え書きを合わせて欄の 1 行に収まらないときだけ、名前と添え書きの間でも折る（欄の外へはみ出さない）。エピソード詳細のスタッフ欄・作品のページのエピソード一覧・トップの話のカードも同じ。

シリーズ詳細「エピソード一覧」は単一シリーズなので `episodes-index-section` を 1 個出す。外側の `<section id="episode-list">` 枠・`<h2>エピソード一覧</h2>` 見出し・エピソード未登録時表示は保持し、内側のみ `episodes-index-section` で構成する。シリーズ詳細ではすぐ上の基本情報に年度・放送期間・全話数が出ていて重複するため、シリーズ単位の見出し行 `<h2 class="episodes-index-heading">` はシリーズ詳細テンプレからは出さない。枠線ボックスの体裁も `site.css` の `#episode-list .episodes-index-section` でシリーズ詳細スコープ限定に解除し、素のリストとして見せる。ホームの「今後の放送予定」「最新エピソード」は外側の `<section id="upcoming-episodes">`／`<section id="latest-episodes">` 枠と各 `<h2>` 見出しを保持し、その下にシリーズ単位の `episodes-index-section` を入れ子で並べる。並び順は「今後の放送予定」＝放送日昇順、「最新エピソード」＝放送日降順で、セクション（シリーズ）の並びも各シリーズ内の最小（昇順時）／最大（降順時）放送日で同方向。ホーム内側の `episodes-index-section` には `id` を付けない（左サイドのセクションナビの重複表示防止）。「今後の放送予定」の最後には、エピソードの行がまだ 1 話も無く、開始日が先の TV シリーズ（種別 `TV`、公開中のもの）を開始日の順に節として足す。節の見出しはほかの作品と同じで、話の一覧の代わりに開始の予定（`.home-planned-start`）を 1 行だけ出す。開始の予定は開始日の確かさ（`start_date_precision`）までで切り、「2027年 放送開始見込」「2027年2月 放送開始見込」「2027年2月7日 放送開始見込」のようにする（`JpDateFormat.PlannedStartWhen`）。ホームのエピソード staff サマリは `SeriesGenerator.GetEpisodeStaffSummaries()` の memoize 結果を参照するため、ビルドパイプラインは `SeriesGenerator` → `HomeGenerator` の順で実行する。

ホーム「今日の記念日」は日本時間の今日を基準にした JS 動的描画（`anniversaries.js`）で、ep-row 構造に準じた表示。1 話ずつ放送年代が異なるため `episodes-index-heading` は出さず、各 ep-row の上に「n年前　シリーズ (放送年度)」のシリーズ表記行を添える。記念日行はスタッフバッジ段を出さないため、記念日 JSON（`home-anniversary-data`）にはスタッフ HTML を載せず、シリーズ放送年度（`sy`）のみを持たせる。

「今日」は端末の時間帯ではなく日本時間（UTC+9 固定。日本に夏時間は無い）の日付で決める（`anniversaries.js` / `calendar.js` / `anniversary-calendar.js` の `japanToday`）。記念日は日本での放送日・公開日・誕生日なので、海外から見ても日本と同じ日の記念日が出る。

統計のエピソード単位ページ（パート尺の長短・アバンタイトル尺の長短・アバンタイトルスキップ回・中 CM 入り時刻の早遅・サブタイトル文字数/漢字率/記号率の多少）は専用の `stats-ep-list` レイアウトで全ページ統一。1 行は左ブロック（順位＋指標値を横並び・本文の約 1.77 倍サイズで `<li>` 内上下中央。指標値は数値のみ＝文字数 / `m:ss` / `h:mm:ss` / 百分率）と右ブロック（上段＝「シリーズ名（シリーズ詳細へのリンク） (年度)」、下段＝第N話のみ＋ルビ付きで改行を除去したサブタイトル〔エピソード詳細へのリンク〕）で構成。同率順位が連続する場合は 2 件目以降の順位表示を空文字にする。アバンタイトルスキップ回は指標値を持たないが、パネルのデザイン・グリッドは他のエピソード単位ページと完全同一とし、左パネルに順位ではなく放映順の回次（1 始まりの連番）を入れる。ルビ付きサブタイトルの補完は `BuildContext` の `LookupEpisodeBySeriesEpNo` でメモリ上のエピソードを引き、行組み立て・同率ブランク化・改行除去は共有ビルダー `StatsEpisodeRows` に集約。使用文字 TOP100（全文字／漢字限定の 2 ページ）も同じ脱テーブル方針で、左は共通の `stats-ep-rank` アクセントパネル（順位＋出現回数）を再利用し、右に対象文字を正方形セル内で上下左右中央寄せした超特大（`stats-char-glyph`）で表示。記号初出現順ページは構造が異なるため従来テーブルのまま。「シリーズ別 TOP5 漢字」（漢字＋繰り返し記号「々」限定、各シリーズ最頻漢字 TOP5、DENSE_RANK の同点同順）は索引「シリーズ別」グループの TOP5 文字直下に配置する。集計は `GetTopKanjiBySeriesAsync`。「記号出現回数・初使用エピソード」ページも脱テーブル化：使用文字 TOP100 と同じ大きな記号グリフ＋出現回数のみのパネル（順位を持たないため `stats-ep-rank value-only` で順位カラムを詰める）に、右側へ初使用エピソード（シリーズと年度／下段は「放送日（左寄せ・括弧なし YYYY.M.D・muted）｜第N話（右寄せ）｜ルビ付きサブタイトル（左寄せ）」を固定幅 3 カラムで全行整列）を並べる。

統計のエピソード単位の順位のページ（上のうちアバンタイトルスキップ回を除く 14 ページと、歴代記録の 1 話のクレジットの順位の 4 ページ）は、冒頭文の下に、上位 3 件の枠・全部の話の分布の図・作品別の内訳・4 位からの行を、この順に置く（部分テンプレート `_stats-episode-rank.sbn`、モデルは `StatsRankingView`）。上位 3 件の枠は 3 位までの全件を出し、単独 1 位だけを全幅の大きい枠に、ほかを半分の幅の枠にする。3 位までが 7 件以上になるページ（同点が多い漢字率・記号率の低い順など）は枠を出さず、全部を行に並べる。分布の図（`StatsSeriesCharts.BuildHistogram`）は全部の話の値を棒で描き、上位 100 件に入った話の分を濃い色で塗って、TOP 100 と TOP 10 の境目に線を引き、境目の値を「TOP 100：2:09 以上」の形で添える（TOP 10 の境目が TOP 100 と同じ値なら TOP 10 の線は引かない）。棒の幅は尺と時刻が 10 秒（範囲が広ければ 20・30 秒）、文字数と人数が 1（範囲が広ければ 2・5）、率が 5%。作品別の内訳は本線の TV シリーズを放送順に並べ、そのページの行に入った話数を横棒で出す（1 話も無い作品も並べる）。4 位からの行は、同じ順位の話を 1 つの行にまとめる（`StatsRankGroup`）。左のパネル（順位・値）は 1 回だけ出し、右に話を縦に並べる。同じ順位の中で同じ作品の話が続く所は、作品名を 1 回だけ出して話を下に並べる（`StatsSeriesBlock`）。話が多いまとまりでは、スクロールの間パネルを固定ヘッダの下に留める。各行と上位 3 件の枠には、題名の下に図と内訳を添える。サブタイトルの漢字率・記号率は題名の中の数えた字（漢字と「々」・記号）に色を付け（`StatsTitleMarker`。ルビの読みは数えない）、1 字 1 マスの並びで数えた字のマスだけを塗り、「漢字 7 / 全 8 字」の内訳を添える。数えた字が 1 つも無い回（率が 0%）は、マスも内訳も出さない。記号の判定は文字統計（`TitleCharStatsBuilder`）と同じ順に当てる。文字数は全部のマスを淡い色で塗って 5 個ずつに区切り、マスの列の長さが文字数になる。パートの尺と中 CM 入りは、その回の放送枠の帯（`StatsPartBand`。パートを放送順に、OA の尺に比例した幅で並べ、帯の幅は 30 分）を添え、そのページの対象のパート（中 CM 入りは CM②）だけを濃い色で塗る。単独 1 位の枠の帯にはパートの名前を書く。帯の前には歴代の偏差値を添える。偏差値は各話のページと同じ式（本線の TV の全話を母集団にした平均 50・標準偏差 10、小数 2 桁）で、中 CM 入りは番組開始からの秒数について求める。尺と時刻の分布の図の上には、偏差値 20〜80 の位置を 10 きざみで添える。アバンタイトルスキップ回は順位を持たないので、上位 3 件の枠と分布の図を出さず、作品別の内訳と、濃く塗るパートの無い帯だけを添える。1 話のクレジットの順位は行に数の横棒（いちばん多い回が端まで届く長さ）を添える。

統計のほかのページにも図を添える。使用文字 TOP 100（全文字・漢字限定）は、頭に字の一覧図を置き、下に順位の行を並べる（部分テンプレート `_stats-char-rank.sbn`）。字の一覧図は 100 字の札を順位の順に並べ、出現回数が多い字ほど札を大きくする（大きさは回数の比の 0.8 乗で決める）。全文字のページの札は字の種類（漢字・ひらがな・カタカナ・英字・数字・記号。文字種別比率と同じ 6 色）で色を分ける。漢字限定のページの札は、小学校で習う学年（学年別漢字配当表の 1,026 字。小 1〜小 6）・中学以降で習う常用漢字（常用漢字表 2,136 字の残り）・常用漢字でない字の 8 色で分ける（`KanjiGrades`）。色の凡例には一覧に出てくる区分だけを出す。順位の行は、同じ順位（同じ出現回数）の字を 1 つの行にまとめ（`StatsCharGroup`）、左のパネル（順位・出現回数）を 1 回だけ出す。字は頭の図と同じ色の地に白い字の札で出し、その右に作品ごとの使われ方の棒（本線の TV シリーズを放送順に並べ、その字がいちばん多く使われた作品を最も高く、最も濃くする）と、いちばん多く使われた作品の名前と回数を置く。棒の列には、放送順の 5 作ごとに赤い細い線を引く（5 年・15 年の区切りは点線、10 年・20 年の区切りは破線）。棒の列の上の年にも同じ位置に線を引く。作品 × 字の回数は `SubtitleStatsRepository.GetSeriesCharCellsAsync` で引く。記号出現回数・初使用エピソードは、並び（初使用の早い順・全件）を変えずに、頭に記号の札を初使用の年ごとにまとめた図を置き、初使用の回の題名の中のその記号に色を付け、題名の下に同じ作品ごとの棒といちばん多く使われた作品を添える。統計で扱う対象の字（札・行の字・シリーズ別 TOP5 の字・記号出現回数の表の見出しの記号）と、サブタイトル統計の順位のページ・記号出現回数のページに出すサブタイトルは Shippori Mincho の ExtraBold で出し、説明の文は本文の書体のままにする。シリーズ別 文字種別比率は表の上に作品ごとの 100% の積み上げ横棒（漢字・ひらがな・カタカナ・英字・数字・記号の 6 色。区切りの幅は文字数の比で、8% 以上の区切りに率を書く）を並べる。シリーズ別 記号出現回数の表はセルの地色を回数に応じて濃くする（表でいちばん多い回数を最も濃くし、回数の比の平方根で決める。0 回は塗らない）。シリーズ × パート別は冒頭にアバンタイトル・A パート・B パートの箱ひげ図（`StatsSeriesCharts.BuildBoxPlot`。本線の TV シリーズを放送開始年の順に並べ、各話の尺の最小値・最大値・四分位範囲・中央値・平均値を描く。縦軸は 1 分きざみで、A パートと B パートはいちばん短い回の手前から始める）を置く。

シリーズ別の順位のページ（平均文字数・漢字率・記号率の 3 ページ）は、冒頭文の下にグラフ、その下に順位の行を置く（共通の部品 `_stats-series-rank.sbn`）。グラフは `StatsSeriesCharts` がビルドのたびに集計値から描く SVG で、ページに直に埋め込む。横軸は放送開始年。平均文字数のページは各話の文字数の箱ひげ図で、ひげは最小値〜最大値、箱は四分位範囲、箱の中の線は中央値、右の三角は最頻値、線で結んだ丸は平均値を表す（四分位数は順位を線形に補間して求める。各話の文字数は `GetTitleLengthsBySeriesAsync` で取る）。漢字率・記号率のページは作品ごとの率の折れ線グラフ。どちらの図も全作品でいちばん大きい値といちばん小さい値を赤で描き、作品ごとの印にマウスを載せると作品名と数値を出す。幅の狭い画面では図の幅を保ち、図だけを横にスクロールさせる。順位の行はエピソード単位ページと同じ `stats-ep-list` の作りで、左ブロックに順位と値、右ブロックの上段に「シリーズ名（シリーズ詳細へのリンク） (年度)」、下段に値の横棒と内訳を置く。横棒は、いちばん大きい値の行が端まで届く長さにする。内訳は平均文字数のページでは話数、漢字率・記号率のページでは「漢字 232 / 総文字数 705」の形。同じ順位が続くときは 2 件目から順位を空にする。

ホーム「今日の記念日」は誕生日対応。埋め込み JSON `home-anniversary-data` はエピソード放送日に加えて、映画公開日・キャラクター誕生日・人物誕生日を 1 配列に種別タグ `k`（`ep` / `mv` / `cb` / `pb`）付きで内包する（プロパティ名は容量削減のため短縮形。`HomeGenerator.BuildCalendarDataJsonAsync`）。`anniversaries.js` は `k==='ep'` のみエピソードロジック（今日／今週）に流し（オトナシリーズの話は作品名の前に 🌙 を添える）、`cb` / `pb` のうち閲覧日と月日が一致するものを「今日の記念日」内でエピソード行より上に積む。キャラクター誕生日は `character_kind` を問わず月日の入ったキャラすべてを対象に、`characters.name` をシリーズ表記行とともに表示（プリキュアはキーカラーバッジを添える。バッジ文字色は地色の相対輝度から暗/明グレーを自動算出）。代表シリーズは「`series_precures` のうち放送開始が最も早いシリーズ」、代表 precure は「最小 `precure_id`」で決定的に解決。人物誕生日は氏名リンクで、生年は `birth_year_visibility = 'PUBLIC'` かつ判明時のみ年齢を併記（没年がある人物＝亡くなった人には年齢を添えない）。映画（`mv`）は今日の記念日には出さずカレンダー専用。

人物誕生日（`pb`）をホームのカレンダー・今日の記念日・記念日の日別ページに出すのは、シリーズに深く関わった人物だけに絞る（`BirthdayCalendarEligibility`。関与索引の構築直後に Pipeline が 1 回だけ決めて `BuildContext.BirthdayCalendar` に置く）。声の出演がある人物は、出演回数（TV の 1 話も映画の 1 本も 1 回と数える。声の出演一覧の 📺 話数と 🎥 本数の合計と同じ数え方）が 10 回以上（`VoiceCastMinAppearances`）。声の出演が無い人物は、OP のクレジットか各話のチーフ（脚本・絵コンテ・演出・作画監督・美術。歴代記録・エピソード詳細の担当回数と同じ判定 `EpisodeChiefRoles`）として、TV・映画のどちらかのクレジットに載ったことがあり、本編のクレジットが通算 10 回以上（`MainStaffMinCreditAppearances`）の人物。加えて、TV シリーズの主題歌（OP・ED）を歌った人物（ユニット名義の曲はメンバーを、キャラクター名義の曲はその声優を含める。コーラスだけの参加と挿入歌は含めない）と、役職を問わず TV・映画の本編のクレジットに通算 100 回以上（`MinTotalCreditAppearances`。人物詳細の「本編クレジット」の 📺 話数と 🎥 本数の合計と同じ数え方）載った人物も出す。声の出演がある人物でも、これらに当たれば出す。主題歌・挿入歌の作家、挿入歌だけの歌唱、劇伴の作曲・編曲、音盤の音楽クレジットだけの人物は出さない。人物詳細の誕生日はこの絞り込みに関係なく出す。プリキュア役の声優さん（`precures.voice_actor_person_id`）は出演回数に関係なく出す。出す人物は並びのために段に分ける（`BirthdayCalendarEligibility.TierOf`。ホームの埋め込み JSON では `pt`）：0 = プリキュア役の声優さん、1 = メインスタッフ（OP のクレジットか各話のチーフとして載り、本編のクレジットが通算 10 回以上の人物）、2 = そのほか。同じ段の中は本編のクレジット回数（`CreditCountOf`、JSON では `pc`）の多い順で、カレンダーと今日の記念日・日別ページで同じ並びにする。

ホーム「今月のカレンダー」は、初期表示として日本時間の今日の当月 1 か月分を表示する JS 動的カレンダー（`calendar.js`、`home-anniversary-data` を `anniversaries.js` と共有）。キャプションは「‹ 前月ボタン｜大きな月名（中央揃え）｜翌月ボタン ›」の一行構成。1 月→前年 12 月・12 月→翌年 1 月の年跨ぎも処理。各日セルにその月日の項目をチップで縦に積み、優先順は**キャラクター誕生日 > 映画公開日 > プリキュア役の声優さんの誕生日 > メインスタッフの誕生日 > TV 放送 > そのほかの人物の誕生日**（人物は同じ段の中で本編のクレジット回数の多い順）（記念日のカレンダーのページも同じ並びで、その日の出来事は省かずに全部載せる）。プリキュア誕生日チップは変身前名義をキーカラーバッジで、プリキュア以外のキャラは名称を凡例と同じピンクのバッジ（地 #ffd9ec・字 #9b2c66）で表示。チップ先頭に種別絵文字を付す：TV 放送は 📺（オトナシリーズ（種別 OTONA）の話は 🌙。配色は TV 放送と同じ。JSON の印は `o`）、映画は 🎥、キャラクター／人物誕生日は 🎂。映画はシリーズ略称、TV 放送は「シリーズ略称＋#話数」で表示（カレンダー UI に限り `title_short` を用いるポリシー例外）。本日セルのハイライトは実際の当月を表示しているときだけ付与し、日曜・土曜は配色で区別。データ空・JS 無効環境では section ごと非表示。凡例を併記。

月の表示（幅 720px より広い画面）では、ふだんはキャラクター誕生日のチップだけを出し、映画公開・人物誕生日・TV 放送は種別ごとの件数の小さな札（色は開いたときのチップと同じ）にたたんで、日付の右に並べる（日付は幅をそろえた枠の中で中央に置き、札の始まる位置をそろえる）。件数の札は 1 つのマスに 3 つ並ぶ大きさで、4 種別（映画・人物誕生日・TV 放送・オトナシリーズ）とも出る日だけ 4 つ並ぶ小さい札にする。月名の行の右端には「全部開く」のボタンを置く。押すと全部の行が開いたままになり（もう一度押すとたたむ）、押した状態は端末（localStorage）に覚えておく。「今日から 7 日間」の縦並び（幅 720px 以下）でも同じく、キャラクター誕生日のほかは件数にたたむ。スクロールやマウスでは開閉しない（スマホの縦並びでも、タブレットの月の表示でも同じ）。開閉は高さの遷移でなめらかに動かし、動きを減らす設定の端末では動かさない。ホームの「今後の放送予定」「最新エピソード」は、`/episodes/` と同じ部品をホームだけ詰めて組む：話数と放送日を横に並べ、題名は改行を入れずに出し、スタッフはどの回も 2 行（1 行目が脚本・絵コンテ・演出、2 行目が作画監督・美術）に固定して、役職ごとのかたまりの途中では折らない。かたまりが 1 行の幅より長いとき（作画監督が何人もいる回など）だけ、名前の並びを「、」の後で折り、2 行目からも札の右にそろえる。話数と放送日・題名は、スタッフの 2 行に対して上下の中央に置く。ホームの商品・書籍のカードは、ジャケットの大きさを変えずに下の文字の部分を詰める（題名は 2 行まで、発売日と価格は 1 行）。ジャケット画像がまだ無い商品は、大きな空の枠を出さず、横 1 行の札（小さな空の枠・「予約受付中」の印・題名と発売日と価格・購入のボタン）にする。「今日の記念日」の札は、頭に種別の絵文字（誕生日は 🎂、TV 放送は 📺、オトナシリーズは 🌙）を付け、誕生日は「誕生日 名前」の 1 行の札を横に並べ、エピソードは「N年前・作品（年）・第N話・題名・放送日」を 1 行に並べる（幅 640px 以下では 2 段）。商品詳細・書籍詳細の「基本情報」は、見出しの下の段で、左にジャケット（表紙）、右に「項目名と値」の並び（罫線の無い `dl.fact-list`）を置く（幅 640px 以下では縦に積む）。購入のリンクはその段の下に、トップの「Blu-ray・CD のご案内」と同じ行の作り（`.shop-box`）で置く。商品は 1 行にまとめ、画像の小さな枠・商品名の右に、登録のある版のボタン（CD とデジタル、紙と Kindle）を並べる。ボタンが Amazon へのリンク。枠の見出しは、デジタル版（書籍は Kindle 版）があるときだけ「購入・試聴」（書籍は「購入・閲覧」）、無ければ「購入」。枠の下に広告である旨の注記を置く。この枠はテンプレートがそのまま出し、`shop-box.js` は触らない（`data-shop-series` を持たない）。スマホのメニュー（ハンバーガー）は、検索ボックスをパネルのいちばん上に置き、グローバルナビを 2 列に並べる。メニューの下の「新しい記事」の一覧（`.mobile-nav-posts`。日付・種別の札・題名）の見た目もこの CSS に持ち、precure.news のメニューが使う。

##### シリーズ一覧の並べ方（種類順・年度順）

`/series/` は「種類順」と「年度順」のタブで並べ方を切り替える（切り替えはクリエイターの一覧と同じインライン JS）。種類順は TV シリーズ・映画・オトナシリーズ・ショート・イベント・スピンオフの区分ごとのセクション（下記）。年度順は、プリキュアの年度（TV シリーズの放送開始から次の TV シリーズの放送開始の前日まで）ごとに 1 段（見出し「2004年度」、id `year-2004`）にまとめ、その年度の TV・秋映画・春映画・スピンオフ類のカードを放送開始・公開日の順に並べる（`SeriesGenerator.BuildYearGroups`。最初の TV より前の作品は最初の年度）。年度順では区分が混ざるので連番は出さない。年度順のときだけ「TV シリーズ／秋映画／春映画／スピンオフ・イベント」の ON/OFF のトグルスイッチ（年表の「主な方のみ」と同じ `.rtl-switch`）を出し、OFF にした区分のカードを隠す（ルートの `data-hide-{区分}` を CSS が解決し、作品が 1 つも出ない年度は段ごと隠す）。カードの中身は種類順と年度順で共用の部品（`_series-card-tv.sbn` / `_series-card-movie.sbn` / `_series-card-simple.sbn`）。

左のもくじ（`section-nav.js`）は 2 段のツリーを持てる。`<section id>` の中に `data-section-nav-child` と `id` を持つ要素があれば、その section の子の行として 1 段下げて並べる（ラベル・年・件数は section と同じ `data-section-nav-label` / `data-section-nav-year` / `data-section-nav-count`）。子の行は親と同じ縦線の上に小さめの丸で並び、開くのは現在地の section（`.is-open`）の下だけ。現在地は、現在地の帯の中に子の要素があればドキュメント順で最初の子とその親、無ければ section で決め、ナビがナビ自身の高さを超えたときは現在地の子の行が見えるようにナビの中だけを動かす。スマホのメニューの「もくじ」も同じく現在地の section の下だけを開く。`/series/` の種類順では作品の行（`li`）に `id="series-{slug}"`・題名・開始年（`TvSeriesRow.NavYear` / `MovieSeriesRow.NavYear`）を付け、区分の下に作品を並べる。映画の行は、題名をシリーズ名の部分（`MovieSeriesRow.NavPrefix` → `data-section-nav-prefix`。上の段に 7 割の字で）と副題（`NavLabel`）の 2 段に分ける（ナビの幅で「映画 プリキュアオール…」と切れて見分けられなくなるのを避ける）。分け方（`SeriesGenerator.SplitMovieNavTitle`）は、頭の「映画」を脇に置いて（上の段には題名どおり残す）、親の作品の題名で始まっていれば（！？の全角・半角は同じとみなす）その後ろから、始まっていなければ頭から最初の空白で切る（「映画 HUGっと！プリキュア♡ふたりはプリキュア」「わんだふるぷりきゅあ!ざ・むーびー!」が上の段）。副題の頭が数字だけの語なら上の段に入れ（「映画 ふたりはプリキュアMax Heart 2」）、空白が無ければ分けず題名のまま 1 行（春映画で「プリキュア」で始まるものは、上の段を「映画 プリキュア」、下の段を「ドリームスターズ！」のように残りにする）。ホバーで出す全文は `data-section-nav-title` の題名。年度順も年度の section の下に作品を並べ（id は `year-series-{slug}`。親の行が年度なので子の行に年は付けない）、子の印の無いページは今までどおり 1 段。作品ごとの区切りを持つページは、どれも作品の section（またはカード）に id・`data-section-nav-label`（題名）・`-year`（開始年）・`-count`（件数。あるページだけ）を付けて、左のもくじに作品を並べる（シリーズ一覧・キャラクター・楽曲・商品・書籍・劇伴の一覧・歴代プリキュア・フォントの一覧〔件数なし〕・統計の作品ごとのエピソード集計〔件数なし〕、クリエイターのスタッフ・声の出演・歌唱・音楽制作の各タブと役職ごと・音楽の役職ごとの一覧の初参加順）。映画・春映画・併映の短編の題名は、どのページでも同じ決まり（`MovieNavTitle`。テンプレートの `nav_prefix` / `nav_main`）で上の段（`data-section-nav-prefix`）と副題（ラベル）に分け、ホバーの全文は `data-section-nav-title`。もくじはタブの切り替えのほか、タブの中の並べ替えの切り替え（`[data-sort-panel]` の hidden）と、ページの根元（`.products-tabs`）の属性（区分の ON/OFF・「プリキュアを演じた方のみ」）の変化でも組み直し、現在地の行（親・子とも）がナビの見える範囲に入るようナビの中だけを動かす。

##### シリーズ一覧 TV サブ行（プリキュア／スタッフ バッジ）

シリーズ一覧のカードのスタッフのバッジと、シリーズ詳細のメインスタッフ（OGP カードを含む）に出す役職は、作品ごとの表 `series_key_staff_roles` で決める。行のある役職だけを並び順（`display_order`）の順に出し、行の無い作品にはメインスタッフを出さない（作品の種別ごとの決まりは持たない）。役職のクレジットが無ければ、行があってもその役職は出ない。バッジの色は行の色（`badge_color`）で、地にその色の 13%・枠に 42% を敷き、字はその色を暗くして地との間で 4.5:1 のコントラストを満たす最も明るい色にする（`RoleBadgeColor`。style 属性で当てる）。OGP カードの役職名も同じ色。行はエピソード管理アプリ（Episodes）の「シリーズ編集」画面の「メインスタッフ」の欄で、役職を選んで足す・消す・上下に並べ替える・色を選ぶ（役職を選ぶと、ほかの作品でその役職にいちばん多く使われている色が入る）。「保存」で作品の行をまとめて置き換える。

シリーズ一覧のカードとシリーズ詳細のメインスタッフ（OGP カードを含む）の名乗りは、その作品のその役職でクレジットされた名義（最初に出た順。作品の途中で改名していれば「 / 」でつなぐ）で出す。改名した方も当時の名前で出し、サイトでの今の名乗り（表示名義）と違うときは「上野 ケン (玖遠 らぎ)」のように今の名乗りを括弧で少し小さく（0.9em。所属屋号の 0.8em より大きい）添える（空白・中黒の違いだけの表記の揺れには添えない。改名でも名義の使い分けでも添える）。リンク先は人物のページ。役職のバッジは画面の役職の表記（`credit_card_roles.role_label_text`。無ければ役職名）で出し、同じ役職でも表記の違う人は表記ごとに別のバッジに分ける（映画の「企画」と入れたプロデューサーは「企画」のバッジ）。シリーズ一覧のカードでは、並んだ役職の人がまったく同じ（人物・名義・今の名乗り・所属の並びが一致）とき、バッジを並べて名前を 1 回だけ出す（キャラクターデザインと総作画監督が同じ人なら「［キャラクターデザイン］［総作画監督］名前」）。並びが離れた役職や、一部の人だけが重なる役職はまとめない。シリーズ詳細のメインスタッフは役職ごとに出す。TV の作品のシリーズ詳細のメインスタッフは、その役職でクレジットされた回が全話でないとき、名前の後ろに回の範囲（「(#1〜18)」）を添える。この判断では、OP のクレジットが無い回（放送前の先の回や、ED だけの仮クレジットの回）は、それより前で OP のクレジットがある最後の回の OP が続いているとみなし、その OP に出ている人はその回にも出たものとして数える（`SeriesGenerator.OpInheritanceFor`。エピソード詳細・人物のページ・集計の数には効かせない）。

`/series/` の TV シリーズセクション（カード型リスト `series-card-list`）は、各 TV シリーズカードの本体（番号／タイトル／放送期間／話数）の下にサブ行（プリキュアバッジ → スタッフバッジ）を出す。いずれの段も該当データが 0 件ならその段を出さず、両方 0 件ならサブ行自体を出さない。集計対象は TV シリーズのみで、映画・スピンオフ等のセクションはサブ行を持たない。デスクトップ（幅 900px 以上）ではプリキュアバッジを左の列、スタッフバッジを右の列に並べ、それぞれの列の中で折り返す（スマホは縦に積む）。スタッフの字はエピソード一覧のスタッフと同じ本文の 0.7 倍。本体の期間と話数（映画は公開日と尺）はベースラインでそろえる。

プリキュアバッジは当該シリーズに紐付くプリキュア（`series_precures`、`display_order` 昇順・同値時 `precure_id` 昇順）を 1 体 1 バッジで並べる。各バッジは `/precures/{precure_id}/` へのリンクで、表記は名義連結：`pre_transform_alias_id`（変身前）→ `transform_alias_id`（変身後）→ `transform2_alias_id`（変身後 2）の各 `character_aliases.name` を、この順で「 / 」連結する（歌唱の表記と同じ変身前 → 変身後の順）（NULL・未解決の名義は除外。すべて空のときのみ変身後名義へフォールバック）。`characters.name` は表記には用いない。標準担当声優（`precures.voice_actor_person_id`）が登録されていれば連結名の後ろに「 (CV: ○○)」を付す。この名義連結ロジックは `/precures/{id}/` 詳細ページの h1 と共有する（共有ヘルパ `PrecureNaming.JoinAliasNames`）。

バッジの地色はプリキュアマスタの `key_color`（`char(7)`・`#RRGGBB`・NULL 可、フォーマットは CHECK 制約 `ck_precures_key_color` で担保）。文字色は地色を WCAG 2.x 定義の相対輝度（linearized sRGB の加重和 0.2126R + 0.7152G + 0.0722B）に変換し、しきい値 0.179 を境に暗グレー `#1a1a1a` ／明グレー `#f5f5f5` を自動で出し分ける。ボーダーは文字色側に寄せた半透明色（暗文字側 `rgba(0,0,0,.22)`／明文字側 `rgba(255,255,255,.30)`）。地色・文字色・ボーダーはビルド時に算出され、バッジ要素のインライン `style` として出力する。`key_color` 未設定または不正値のプリキュアはインライン色を持たず、`.precure-badge` の CSS 既定で描画される。色解決は `SeriesGenerator.ResolveBadgeColors` に集約、バッジ整形は `BuildPrecureBadges`。

色見本が 1 色の塗りでないプリキュア（キュアサマー）は、`key_color_gradient`（`varchar(512)`・NULL 可）に左から右への色の並びを「`#RRGGBB 位置%`」をカンマと空白でつないだ形（例 `#F1346E 0%, #FF65F8 19%, …`。2 色以上、位置は 0〜100 で左から右へ）で持つ。形式は CHECK 制約 `ck_precures_key_color_gradient` と `PrecureDataStars.Data.Text.KeyColorGradient` で担保する。読める値があれば、プリキュアの札（シリーズ一覧・ホームの今日の記念日・カレンダー・記念日のページ）の地色は `linear-gradient(to right, …)` になり（`KeyColorBadge.Resolve`）、キャラクター詳細の OGP カードは色帯を上から下へ、透かしを左から右へそのグラデーションで塗る（各色は 1 色のときと同じく見える濃さに寄せる。`OgCardColors.ForKeyColorGradient`・`OgCardSpec.BandGradient`）。文字色・ボーダー色、OGP カードの年表の地色など 1 色が要る所は `key_color` を使うので、グラデーションのプリキュアにも `key_color` を入れる（グラデーションの真ん中の色）。入力用のデスクトップアプリ（Catalog）の「プリキュア」タブでは、肌色の右に 1 色とグラデーションの入力欄と塗った見本を置き、保存の前に形式を確かめる。

##### シリーズ詳細の「主題歌・挿入歌」セクション

引き当て元はシリーズ種別で分かれる。`credit_attach_to='SERIES'`（映画系）は `series_theme_songs` をそのまま並べ、`credit_attach_to='EPISODE'`（TV / SPIN-OFF / OTONA / SHORT）は `episode_theme_songs` を `(theme_kind, song_recording_id, is_broadcast_only)` の 3 つ組でシリーズ単位に畳む（`ThemeSongSeriesAggregator`）。行の体裁は両者共通の `ts-card`（区分バッジ／曲名リンク／歌・コーラス・台詞・作詞・作曲・編曲のメタ行）で、集約側だけが曲名の右に使用話数ラベルを持つ。

録音に公式 YouTube URL（`song_recordings.youtube_url`）が登録されていれば、見出し行と歌の行の間に動画を置く（下記「楽曲録音の YouTube 動画」）。

配信音源（YouTube のアートトラック）があれば、カードの右上に再生ボタンを置く（エピソード詳細の主題歌カードも同じ。サイズの指定がある主題歌カードはサイズごとに 1 つずつ横に並べる。違うサイズを 2 つ以上使ったカード〔デパプリの ED の Type.I〜IV など〕は、サイズの札を見出しの下に 1 つ 1 行で縦に並べ、札の右にそのサイズの再生ボタンを置き〔札の列とボタンの列の 2 列の格子でそろえる〕、どの札にも当たらないボタン〔サイズの指定が無い話の、録音の既定の音源〕だけをカードの右上に置く。`ThemeSongCardParts.SizeRows` / `LoosePlays`）。エピソード詳細・シリーズ詳細の主題歌・挿入歌では、同じ録音を OP・ED・挿入歌として使っていたらカードを 1 枚にまとめ、区分のバッジを使った順に並べる（まとめるのは録音・本放送限定の印〔エピソード詳細ではインストゥルメンタルの印も〕が同じものだけ。シリーズ詳細は区分が 2 つ以上なら各区分のバッジの直後にその区分の使用話数を置く。区分が 2 つ以上のカードの見出しは、左に区分のバッジ〔と使用話数〕を 1 区分 1 行で縦に積み、右の曲名・サイズ・再生ボタンをその縦の真ん中にそろえる。幅 600px 以下では 1 行目を区分の積みと再生ボタン、2 行目を曲名・サイズにする。`ThemeSongCardParts`）。鳴らす音源は録音ごとに `ThemeArtTrackIndex`（SiteDataLoader で 1 度だけ組み立て、`BuildContext.ThemeArtTracks`）が選ぶ。候補は歌入り（パート未設定・`VOCAL`・`_ANY`）で埋め込み可と確認済みのトラックだけで（日本で再生できない音源と、確認から 30 日を過ぎた音源は SiteDataLoader が外す）、次回予告（`NEXT`）は除く。TV サイズ系（`TV` / `TV_*`）と映画サイズ（`MOVIE`）を優先し、無ければ他のサイズ。同じ優先度では発売の早い盤を採り、それが YouTube Music Premium 会員限定なら同じサイズで誰でも再生できる盤の音源を代わりとして持つ（`data-art-track-alt-id`）。プレイヤーは既定では会員限定の音源をそのまま鳴らし、代わりを鳴らすのは、閲覧者が会員限定を表示しない設定にしているときと、そのページで会員限定の音源が再生できなかった（2.5 秒たっても読み込み中にすらならなかった、または読み込み中になったまま 5 秒たっても鳴り出さなかった）ときで、後者はその曲をその場で代わりの音源で鳴らし直し（連続再生なら同じ並びのまま組み直し）、ページを離れるまで以後の曲も最初から代わりを鳴らす（設定としては保存しない）。代わりが無い曲で再生できなかったときだけ、会員限定の音源を今後隠すかを尋ねる。カラオケしか無い録音にはボタンを出さない。リストは押した 1 件だけ鳴らす（`data-art-track-mode="single"`）。歌の一覧（/songs/）のカードにも、種別の札の横に同じ再生ボタンを置く。こちらは曲を通して聴く用に、同じ索引の選び方でフルサイズを優先する（`preferFullSize`。フルサイズとサイズ未設定 → そのほか → TV サイズ・映画サイズの順。`BuildContext.SongListArtTracks`）。カード全体は曲の詳細へのリンクのままで、ボタンだけはリンクより上で押せる。会員限定の音源を鳴らしているときは、画面下のプレイヤーと再生できなかったときの確認ダイアログに「YouTube Music で開く」（`music.youtube.com/watch?v=動画ID`）を出す（iPhone・iPad や Safari などのブラウザは埋め込みのプレイヤーへ閲覧者のログイン状態を渡さず、会員でもページの中では再生できないため。`art-track-player.js` / `art-track-pref.js`）。

使用話数ラベルは `EpisodeRangeCompressor` の圧縮表記（「#1～49 (全話)」「#37～47」「#26, #46」）。既定行（`is_broadcast_only=0`）の使用範囲に本放送限定行の差し替えが重なるときは「（本放送では #35～38 を除く）」を後置する。除外区間は「既定行の話数のうち本放送限定行と重なるもの」と「既定行の範囲内の穴のうち本放送限定行が埋めているもの」の和で求め、後者は範囲表記側にも足し戻して連続範囲＋附記の形で読ませる。穴を埋め戻すのは、その話に同じ種別の既定行（別の曲）が無いときだけ（後期 ED の既定行と本放送限定行が並立している話を、前期 ED の範囲に取り込まない）。

並び順は「使用の早かったもの」優先で、初出話数の昇順 → 劇中順（OP → 挿入歌 → ED）→ 本放送優先 → `song_recording_id` の 4 段。途中から使われ始めた挿入歌や後期 ED は種別でまとめず初出話数の位置に並ぶので、放送を追う順に読める。`usage_actuality='CREDITED_NOT_BROADCAST'` の行は使用実績ではないので集約に含めない（`BROADCAST_NOT_CREDITED` は実際に流れた事実なので含める）。備考は話ごとの記述なのでシリーズ単位には畳まない。主題歌が 1 件も無いシリーズではセクション自体を描画しない。

##### 楽曲録音の YouTube 動画

楽曲詳細（`/songs/{id}/`）の各録音セクション（h2 の直下、歌・出典の行より上）と、シリーズ詳細「主題歌・挿入歌」の `ts-card`（見出し行の直下）には、録音の `youtube_url` から抽出した動画 ID で YouTube の動画（560×315、狭幅では 100% 幅・16:9、`div.youtube-embed`）を置く。エピソード予告と同じ置き場（`_youtube-facade.sbn`）で、最初はサムネイルと再生ボタンだけを出し、押されたら `yt-facade.js` が埋め込みのプレイヤー（自動再生つき）に差し替える（プレイヤーの JS を押されるまで読まない。スクリプトが動かない環境では `<noscript>` のプレイヤーを出す）。サムネイルは後回しで読む（`loading="lazy"`）。ただし、ページの最初の画面に出るエピソード詳細の次回予告と作品詳細の本予告は、呼ぶ側で `yt_eager` を立てて先に読む（`fetchpriority="high"`。スマホではこれがいちばん大きい要素になる）。URL 未登録または ID を抽出できない録音には何も出さない。動画 ID の抽出はエピソード予告と共通の `YoutubeUtil.ExtractId`。

##### ショートアニメ「ぷちきゅあ」の作品詳細と、人物・企業/団体の詳細

ぷちきゅあは YouTube で配信する短い作品で、話・動画・スタッフを専用の表（下の「ぷちきゅあ系テーブル」）に持ち、`PetitcureIndex` に読み込む。この索引は本編クレジットの関与索引（`CreditInvolvementIndex`）にも音楽クレジットの索引にも混ぜない。そのため、担当の数の札・OGP カード・初担当・年表・説明文・クリエイターの一覧・役職詳細のどれにも入らない。表示の行は `PetitcureSectionBuilder` で組む。役職は概要欄の役職名を「・」で分けたもの（「コンテ・演出」は「コンテ」と「演出」の両方に入る）で、役職詳細へはリンクしない。

- 作品詳細（`/series/petitcure/`）は、いちばん新しい話の動画（ページの先頭）→ 基本情報 → メインスタッフ → 主題歌・挿入歌 → エピソード一覧 → スタッフ、の順に出す。
  - 基本情報の「配信」の欄には話の動画の公開の時刻のうち、いちばん多い曜日と時刻を「毎週木曜 18:30」の形で出す。
  - メインスタッフはシリーズ構成・ディレクター・コンセプトアート・音楽の 4 つ（`PetitcureSectionBuilder.KeyStaffSpecs`。札の色は TV の同じ系統の役職にそろえる）。人物の名義につながった名前だけを出す。作品一覧のカードにも同じ顔ぶれを出す。
  - 主題歌・挿入歌は話を持たないので映画と同じく `series_theme_songs` から引く。
  - エピソード一覧は 1 本の動画を 1 行にして、話数（`#1・#2` のように 1 本に入る話をまとめる）・公開の日付・長さ・YouTube の動画へのリンク・題に付く飾りの言葉を並べる。列は行をまたいでそろえる（`grid-template-columns: subgrid`）。各話の詳細ページは作らない。
  - スタッフは役職ごとに 1 行で、名前を 1 人ずつ行を分けて並べ、全話を担当していない名前には担当した話数を添える。名前は名義につながっていれば人物・企業/団体の詳細へリンクし、つながっていなければ書かれたままの文字で出す。
  - meta description は「2025年4月配信開始のショートアニメ」の形にする。
- 人物・企業/団体の詳細では本編クレジットの役職の欄にぷちきゅあのカードを混ぜる（`PetitcureSectionBuilder.MergeIntoGroups`）。同じ名前の役職の欄があればそこへ作品の開始日の順に入れ、無ければ同じ形の欄を後ろに足す。混ぜるのは表示用の写しだけで、年表・説明文・構造化データの役職は本編クレジットだけの欄から作る。企業/団体のメンバー履歴にはその企業・団体を所属として添えて載る人も混ぜる。
- 劇伴の一覧のカードの作家は本編クレジットの「音楽」の代わりに、概要欄のスタッフの「音楽」を [音楽] で出す。

##### 継続中シリーズと放送見込み（未完）表記

`series_kinds.credit_attach_to='EPISODE'` のシリーズ（TV / SPIN-OFF / OTONA / SHORT）は、終了日（`end_date`）が未設定なら期間を「2025年2月2日 〜」と「〜」止めで継続中を示す（`JpDateFormat.PeriodOrOngoing`）。`credit_attach_to='SERIES'` のシリーズ（MOVIE / MOVIE_SHORT / SPRING / EVENT）は単一時点扱いで `end_date` が `NULL` でも開始日単独表記のまま。シリーズ詳細ページの基本情報テーブル左セルも同じ方針に揃え、EPISODE 系は「期間」、SERIES 系は「公開」を `<th>` に出す。

ビルド時点で終了していない（`end_date` が `NULL` もしくはビルド時刻より未来）かつ総話数マスタ値（`series.episodes`）があるシリーズは「放送見込み（未完）」とみなし、総話数の直後に「（見込）」を添える。期間にも、終了日が入っているシリーズと、開始日がまだ来ていないシリーズでは「（見込）」を添える（放送が始まって終了日が未定のシリーズは、開始日が確定しているので添えない）。終了済みシリーズは登録済みエピソードレコード数と総話数マスタ値にギャップがあっても確定扱いとする（データ入力残と見込みは別問題なので一緒にしない）。総話数マスタ値が未設定（`NULL`）のシリーズは比較不能なので見込み扱いにしない。総話数マスタ値が未設定かつ継続中（EPISODE 系で `end_date=NULL`）の場合、`/episodes/` 索引やシリーズ詳細のエピソード一覧見出しに出していた「N 話」フォールバックも空文字に切り替えて出さない（確定値が無いため）。

##### シリーズ一覧の映画セクション

`/series/` の映画セクションはカード型リスト（`series-card-list`）として親映画（`kind_code ∈ {MOVIE, SPRING}`）を公開日昇順で並べる。秋映画（`MOVIE`）／春映画（`SPRING`）のシーズンバッジ（`.movie-badge-fall` / `.movie-badge-spring`）はメタ行に並ぶ。親映画には公開日と上映時間を出し（リード文に「映画の登場プリキュアは、クレジットに名前のあるプリキュアに限っています。」と注記する）、TV のカードと同じくプリキュアのバッジとメインスタッフのバッジを出す。映画のプリキュアは `series_precures` に行が無ければ、その映画のクレジットの声の出演のうちキャラの名義がプリキュアの名義（変身前・変身後・変身後 2・別形態）か、それらと同じキャラの名義（「十六夜リコ」に対する「リコ」など）に当たるものから引く（クレジット未入力の映画には出ない）。ただし、プリキュアのマスタの `counts_only_when_transformed` が 1 のプリキュア（TV のレギュラーで、ある映画でだけ変身するキュアモフルン）は、クレジットに出た作品のうち、その作品自身の `series_precures` に行がある作品（変身した作品）でだけ引き、行の無い作品ではどの名義で出ても引かない。親の TV シリーズに紐付くプリキュアを先に TV と同じ表記（変身前 / 変身後 (CV)。声優は標準の声優）で、続けてそれ以外（客演。親の TV シリーズが無い作品〔春映画など〕は全員）を略記（変身後の名前から頭の「キュア」を除いたもの。「キュア」で始まらないシャイニールミナスはルミナス、ミルキィローズはローズ）で出し、どちらもクレジットに出てくる順（OP → ED → そのほか、最初に出た所）に並べる。略記はスタッフの行くらいの字（今までどおりの表記のバッジより一回り小さく）で、所属の TV シリーズ（`series_precures` のうち、映画の公開の時点で最後に所属していた TV。無印と MH なら MH、Yes!5 と GoGo! なら GoGo!）ごとに 1 行にまとめ、作品の切れ目でだけ改行する（スマホでは行の中でも折り返す）。併映の行にも、その作品に出たプリキュアを略記で出す。上映時間は長編（親だけ）の尺で、併映のある映画は同じ行に小さく「(上映総尺 m分ss秒)」（親＋全子〔`MOVIE_SHORT`〕の合計。どれかが `run_time_seconds` NULL なら出さない）を添える。子がすべて SEGMENT の 3 本立ては、親の上映時間（番組全体）か子の合計を出す。尺は「m分ss秒」（秒は 2 桁）。映画のカードは公開日の枠を「2008年11月30日」が収まる幅（8.5em）にして、尺を日付の近くに置く。親映画にぶら下がる子作品（`MOVIE_SHORT`、`seq_in_parent` 昇順）は親カードの中の小リスト（題はスタッフの行より一回り大きく太字）（`<ul class="movie-child-list"><li>…</li></ul>`）として箇条書きで並べる。子作品のタイトルは子作品自身の詳細ページ（`/series/{slug}/`。短編も含め全シリーズが詳細ページを持つ）へリンクする。子単体の上映時間（`RelatedSeriesRow.RuntimeLabel`、`run_time_seconds` NULL なら空）を併記。

#### C. エピソード詳細ページの構成（中核）

`/series/{slug}/{seriesEpNo}/` には次の情報を 1 ページに集約する。節の並びは、基本情報 → スタッフ → フォーマット → パート尺統計 → サブタイトル分析 → アニメ雑誌サブタイトル掲載 → 主題歌・挿入歌 → BGMリスト → クレジット → 外部サイトの順（下の番号は並びの順ではない）。

1. **サブタイトル表示**: `title_rich_html`（ルビ付き HTML）があればそのまま流す。なければ `title_text` をプレーン表示。下に `title_kana` を補助表示。サブタイトル未確定（`title_text` NULL）の話は雑誌掲載状態に応じたプレースホルダ（（サブタイトル「未定」）/（サブタイトル「非公開」））を muted 表示し、h1・ページ `<title>` は鉤括弧の入れ子を避けて「第22話（サブタイトル「未定」）」の形にする（プレースホルダは誌面の案内の引用でネタバレ要素が無いため、サブタイトル解禁ガードは適用しない。一覧系・前後話ナビ・検索インデックスも同じプレースホルダ表示）
   - **テロップ画像**: 確定したサブタイトルは、本編のサブタイトルテロップの体裁で描いた背景透過の PNG（`/subtitles/{シリーズslug}/{話数}.png`、`OgCardRenderer.RenderSubtitleTelop`）を欄の中央に置いて見せる。`<img src>` には CSS・JS と同じく中身のハッシュの先頭 10 桁を `?v=` で付け、画像を作り直したらブラウザが新しい画像を取りに行くようにする。書体は作品の書体の表 `series_font_usages` のサブタイトルの行が指す `fonts.render_font_name`、体裁は作品の書体の表のサブタイトルの行の `decoration`（字の色・フチ・影・光彩・グラデーションなど。字の大きさに対する比のまま、放送の画面と比べて測ったときと同じ計算で画素から描く）。行に装飾が無い作品は、OGP カードと同じ白い字に黒フチ（字の大きさの 0.048）と右下への黒い影（0.037）。字の大きさ（仮想ボディの高さ）はどの回も同じで、本編のいちばん長い行の幅（`subtitle.maxWidth`）に収まらない行は、本編と同じく字を小さくせずその行だけ長体で収める。改行は `title_rich_html` の `<br>` のとおりで、行ごとに中央揃え。画像の大きさは、組んだ行の幅と高さに外周の余白を足して見積もった大きさの四方にさらに字の大きさの 0.5 倍を足して描き、描いた字（装飾込み）の端の外に 2 画素の空きを残して切り抜いて決める（左右は同じだけ切り、行の中央を画像の中央に保つ。傾けて置く「！」や振り仮名が字送りの外へはみ出しても切れない）。全角の空白は 1 字、半角の空白は半字の空きにし、`<small>` の字は 0.65 倍で組む。親字と振り仮名はひとまとまりとして影 → フチ → 白い字の順に重ねる（振り仮名のフチが親字の白い字にかからない）。振り仮名のフチの太さと影のずれは親字と同じ幅。字間と振り仮名の組み方は作品ごとに `series_subtitle_styles`（`series` と 1 対 1。行が無い作品・NULL の列は括弧内の既定値）の列で持つ。`subtitle_kerning` 親字の組み方（`PROPORTIONAL` ＝書体の詰め情報、なければ字面で詰める。`MONO` ＝ベタ組み）、`subtitle_letter_spacing_em` 親字の字間に足す空き（0）、`subtitle_ruby_letter_spacing_em` 振り仮名の字間に足す空き（0）、振り仮名の書体は `series_font_usages` のサブタイトルのルビの行（親字と同じ書体なら親字の書体）、`subtitle_ruby_size_ratio` 大きさ（親字の 0.3 倍）、`subtitle_ruby_raise_ratio` ベースラインを上げる高さ（親字の 1.04 倍）、`subtitle_ruby_oblique_deg` 振り仮名だけにかける斜体の角度（0 度）、`subtitle_line_gap_ratio` 下の行に振り仮名があるときの行と行のあいだの空き（上の行の字の下端から下の行の振り仮名の段の上端まで。親字の 0.28）、`subtitle_line_gap_ratio_plain` 下の行に振り仮名が無いときの空き（上の行の字の下端から下の行の字の上端まで。`subtitle_line_gap_ratio` に振り仮名の段を足した空き＝振り仮名の有無で行送りを変えない）、`subtitle_line_gap_ratio_3` 3 行以上のときの行間（`subtitle_line_gap_ratio` と同じ。指定があれば振り仮名の有無で行送りを変えない）、`subtitle_ruby_overhang_ratio` 親字より長い振り仮名が振り仮名の無い隣の字へはみ出せる幅（振り仮名 1 字分）、`subtitle_ruby_line_edge` 行の端の扱い（行頭は外へ出さず行頭にそろえ、行末は外へはみ出させる。`ALIGN` で両端そろえ、`OVERHANG` で両端はみ出し）、`subtitle_ruby_grouping` 置き方（`MONO` ＝ルビの単位ごとに親字の上、`JUKUGO` ＝まず 1 字ずつ置き、読みが親字と脇の空きに収まらないところだけ隣の振り仮名のある字と読みをひと続きにして熟語全体の中央（行の端でも端にそろえない）、`SPREAD` ＝その読みを熟語の幅に 1 字ずつ均等に並べる、`GROUP` ＝振り仮名のある字が空白をはさまず続くところの読みをいつもひと続きにして、振り仮名の字間で熟語全体の字面の中央に置く。既定は MONO）。振り仮名は字面（インク）の中心を親字の字面の中心にそろえ、親字の幅に収まればそのまま、長ければ両隣へはみ出させ（隣が振り仮名のある字ならその振り仮名の脇の空きまで）、それでも収まらなければその幅まで長体をかける。詰める組み方では、行の途中の単独の「！」「？」（前後に「！」「？」が続かないもの）は全角の幅を取って中央に置き、行末のものは前の字に寄せる。装飾の `punctRunAdvance` などで記号を別に置く作品では、記号のまとまりの最初の字の字面（傾けて置く字は回したあとの字面）が前の字にかからないよう、字面どうしのあいだに字の大きさの 0.08 倍の空きを残し、記号のあとの字も記号の字面にかからないところから組む（まとまりの中は測った字送りのまま）。行送りは行ごとに、下の行に振り仮名があるかどうかで `subtitle_line_gap_ratio` と `subtitle_line_gap_ratio_plain` を使い分ける（本編は、下の行に振り仮名があると行を広げる作品と、行の位置が変わらない作品がある）。画像の上端に振り仮名の段を取るのは 1 行目に振り仮名があるときだけ。字の大きさは画面上 45px 相当（2 倍の画素で描く）、画像の最大幅は 860px で、作品の行の最大幅（`layout` の `subtitle.maxWidth` を字の大きさに対する比に直したもの。本編のいちばん長い行の幅）か画像の最大幅を超える行はその行だけ長体（作品の長体の下限まで）をかけ、それでも収まらなければ全行の字を小さくする。表示は欄の幅まで縮め、スマホ（640px 以下）では字の大きさの上限を 24px（8/15）にする。`alt` はサブタイトルの文字列。サブタイトル未確定の話は画像を作らず、上記の HTML を出す。ビルドの時点で解禁前の話も画像を描くが、画像はぼかせないので、画像とぼかした HTML の両方を解禁時刻つきの枠（`.subtitle-telop-guard[data-reveal-at]`）に入れ、解禁されるか閲覧者が先の題を見る設定にするまでは画像を隠して HTML を出す（`subtitle-embargo.js` が枠に `is-revealed` を付け外しする。隠している間は読み込まないよう `loading="lazy"`）。解禁前の話も OGP カードは題名入りで作り、カード用のメタ（og:* / twitter:*）も出す。カードは画像で隠せないので、解禁前の話は共有ボタンの欄（`.share-buttons[data-share-reveal-at]`）を `hidden` で出し、`subtitle-embargo.js` が解禁時刻を過ぎたときだけ出す（閲覧者が先の題を見る設定にしていても出さない）。画像は作り置き（`SubtitleTelopCacheDir`）に、テロップの描画コードの印（`TelopRenderSourceStamp`。ビルド時に `GenerateOgRenderSourceStamp` が、テロップの体裁で描くコード一式のハッシュを求めて埋め込む。ファイルの文字を読み、改行を LF にそろえ BOM を除いてから求めるので、改行コードの違う作業ツリーでも同じ印になる）・サブタイトル（`title_rich_html`）・書体名・作品ごとの組み方・描き方の版（`OgCardRenderer.TelopRenderVersion`）から作った鍵（`SubtitleTelopRequest.CacheKey`）のファイル名で置き、同じ鍵があれば描かずに出力へ写す（テロップの描画コードを変えると印が変わって全話が描き直しになる。OGP カードの組み方のコードを変えても印は変わらない。コード以外の理由で描き直したいときは版を 1 上げる。書体はファイルの中身ではなく名前で見る）。ビルドの冒頭、DB の読み込みの後・出力に手を付ける前に `SubtitleTelopPreflight` が作り置きを確かめ、描き直しが要る画像の書体（振り仮名の書体を含む）がこの PC に無ければ、書体名と使う作品を挙げて止まる（作り置きで足りる画像は書体が無くても通る）。フォントのページの書体の見本（`FontSampleRequests`）も同じ作り置き・同じ確認に乗る。鍵を最後に使った日を索引（`index.json`）に控え、全体ビルドでは 14 日使われなかった鍵の作り置きを消す。`--refresh-telop` は作り置きを使わずに描き直す（`--page` と併用すれば対象の話だけ）。体裁を放送の画面と画素ごとに比べる測定のために、フォントのページの場面の見本に効く環境変数がある：`PRECURE_FONT_SCENE_TRANSPARENT=1`（地を塗らない透過 PNG で描く。ノンテロップの画面に重ねて比べる）・`PRECURE_FONT_SCENE_GLYPH=1`（装飾を外して白い塗りだけで描く。各話のサブタイトル画像にも効く。字の形を放送の字に合わせ、その上で装飾を当てはめる）・`PRECURE_FONT_SCENE_TEXTS`（場面ごとの役職名・人名・歌詞を差し替える JSON のパス。`{"{作品のスラッグ}/{場面}": {"role": …, "names": […], "lyrics": "…", "namePitch": …}}` の形で、放送の画面と同じ文で描く。`namePitch` は人名の行送りで、見本の人数に合わせて組みの行送りを変えた場面を放送の人数の行送りで描くときに渡す）。どれも作り置きの鍵が分かれ、普段のビルドでは使わない
1-1. **コーナーの動画**: 毎話のコーナー（スター☆トゥインクルプリキュアの「プリキュア星座占い」など）を公式チャンネルが上げた YouTube の動画を、特別予告（本放送時）の下に、パートごとに h3 見出し（動画の行の `heading_text`、無ければそのパートの添え書き `episode_parts.supplement`、それも無ければ動画の題）と動画（`_youtube-facade.sbn`）で出し、動画の行に `note_text` があれば動画の下に 1 行添える。同じパートでも見出しが違えば見出しを分ける。動画は `episode_part_videos` でパートに結び付け、1 つのパートに 2 本あるときは見出しを 1 つにして `video_seq` の順（本放送のものが先）に並べる。動画の無い回には何も出さない。表がまだ無い DB では、無いものとして読む。
1-2. **歴代記録バッジ**: 基本情報（ファクトタイル）の下に、アバンタイトル・A パート・B パートの OA 尺が歴代 10 位以内（長い側・短い側のどちらも。該当のランキングページへリンク）、またはシリーズ内で最長・最短（同率含む。歴代側のバッジが無いときだけ。同種パートを持つ話が 10 話以上のシリーズに限る）の回にだけ 🏆 のピルを出す。順位は 6 のパート尺偏差値と同じ SQL（短い順の順位 `SeriesRankShortest` / `GlobalRankShortest` も同じ `RANK()`）
2. **基本情報テーブル**: 放送日時（「2004年2月1日 8:30〜9:00」。開始が 5:00 より前の深夜の回は前の日の放送として、時刻に 24 を足して「2025年1月11日 26:00〜26:30」と書く。エピソード一覧・作品の各話の表・担当の表・記録・初登場の注記・統計の基準点・記念日カレンダー・OGP カード・本放送の流れの表の時刻も同じ放送日で出す。DB の `on_air_at` は実際の日時のままで、構造化データの公開日と並び順は実際の日時。`JpDateFormat.BroadcastDay`）・シリーズ内話数・通算話数・通算放送回・ニチアサ通算放送回、外部 URL（東映あらすじ／ラインナップ）、YouTube 予告（`youtube_trailer_url` から ID を抽出し、サムネイルと再生ボタンを出して、押されたら埋め込みのプレイヤーに差し替える。`_youtube-facade.sbn`・`yt-facade.js`）。特別予告（本放送時）の URL（`youtube_special_trailer_url`）が登録されているエピソードでは、通常予告の直下に h3「特別予告 (本放送時)」見出し付きで特別予告を並べて埋め込む（未登録なら非表示）
2-2. **スタッフと担当・組み合わせの通算回数**: クレジット階層から作品の表 `series_episode_staff_roles` の役職を抜き出した主要スタッフ行（エピソード一覧の札と同じ。上記「エピソード行レイアウト」）の下に、役職ごと・人ごとの担当回数と、「絵コンテと演出」「演出と作画監督」「脚本・演出・作画監督」の組み合わせが何回目かを開閉の枠で出す（主要スタッフ行そのものには回数を添えない）。閉じた状態は、上の行に役職ごと・人ごとを 1 人 1 かたまりで「[演出] 長牛 豊 16 回目 3か月ぶり」（名前は字だけでリンクにしない。並びはスタッフ行の名前の順。初回は「初担当」）、下の行に組み合わせを 1 組 1 かたまりで「[絵コンテ]×[演出] 2 回目」（役職の札を × でつなぐ。初回は「初」）。絵コンテと演出を同じ方が兼ねた回と、組み合わせの中に 2 人以上いる役職がある回は、組み合わせとして出さない（閉じた状態・カードとも）。閉じた状態とカードの名前は、その回にクレジットされた名義で出し、それが今の名乗り（表示名義）と違うときは、作品のページのメインスタッフと同じく後ろに今の名乗りを小さく添える（「生田目 康裕 (なまため やすひろ)」。空白・中黒の違いだけは添えない。`EpisodeChiefStaffIndex` が回ごとの名義を控える）。「くわしく」で開くと、役職ごと・人ごとのカード（脚本 → 絵コンテ → 演出 → 作画監督 → 美術の順、同じ役職の中はクレジットの順。絵コンテと演出を同じ方が担当した回は役職ごとに 1 枚ずつ）、続いて組み合わせごとのカードを並べる。カードには役職の札（役職のページへのリンク）と「11 回中 9 回目」（初回は組み合わせが「初」、役職ごとが「初担当」）、顔ぶれ（人物ページへのリンク。役職ごとのカードは右端に、本線の TV の放送順で直前の話から続けての担当なら「N話連続」（休止をはさんでも話の並びで数える）、間が空いたなら同じ役職を前に担当した回からの空きを「N年Mか月ぶり」「Mか月ぶり」「N週ぶり」で添える。月数は放送日の日差 ÷ 30.4375 の四捨五入）、放送順の玉の列（その組み合わせ・その方のその役職が現れた全話。各玉はその話へのリンクで、触れると作品名・話数・放送日が出る。今回を大きく、前は塗り・後は白抜き。年が変わる玉の下に年。玉が 7〜16 個の列は年を下 2 けた、17 個を超える列は玉を小さくして年の札を間引く。30 個を超える列は最初・今回の前後 15 個・最後だけを出して間を「…」）、前回・次回のミニカード（ページ上部の前後話カードの小型版。別シリーズの話だけ作品名を添える）を載せる。回数・連続・空きは、特筆すべきもの（「初担当」「初」、節目の回数＝10・25・50 回目とそのあとの 50 回ごと、「N話連続」、26 週以上の空き）だけをピンクにし、ほかは本文の色で出す（閉じた状態・カードとも。`is-notable`）。開いたときだけ「閉じる」の行の左に、どこまでのデータで数えたかの断りを、「（『作品名』第N話までのデータで数えています）」と出す（基準はクレジットのある最新の TV の話）。数え方は `Pipeline/EpisodeChiefStaffIndex`（TV 系の全話を放送順に並べ、本放送限定を除く PERSON / TEXT エントリの集合を顔ぶれとし、人物は名義をまたいでまとめる。役職ごとの回数も同じ索引の `RoleOccurrences`）
3. **フォーマット表**: `episode_parts` から OA / 配信 / 円盤の各バージョンの「累積開始時刻」と「尺」を併記する 24 パート種別対応の表。各媒体ごとに独立して累積タイムコードを計算し、当該媒体に該当パートが無い場合は空セル（—）扱いにして加算しない。フッタに媒体別の総尺を表示。右端の「補足事項」の列に `episode_parts.supplement`（提供サイドスーパー・コーナー名など。「OA時」などの略語は「本放送時」に言い換える）を出す
3-2. **アニメ雑誌サブタイトル掲載**: サブタイトル分析（サブタイトル文字情報）の直後に、アニメ雑誌でのサブタイトル掲載状態を状態バッジ（掲載=グリーン / 非公開=レッド / 未定=グレー）＋担当号・発売日（「2026年9月号 (2026年8月7日発売)」）で表示する。担当号は `magazine_issues` マスタと放送日から `MagazineIssueResolver` が解決する。表示条件は「`magazine_subtitle_status` が非 NULL」かつ「放送日を含む号が号マスタに登録済み」の場合のみで、データなし（NULL）はセクションごと非表示、状態ありなのに担当号未確定（該当号が号マスタ未登録）の場合も非表示のうえビルドログに警告を出す
4. **サブタイトル文字情報**: `TitleCharInfoRenderer` で、サブタイトル中の登場順ユニーク文字ごとに `EpisodesRepository.GetFirstUseOfCharAsync` で初出話を、`GetEpisodeUsageCountOfCharAsync` で総使用話数を、`GetTitleCharRevivalStatsAsync` で 1 年以上ぶりの復活情報を取得し、文字ごとのタイルを横に並べて折り返す形の HTML を生成。初出・唯一だけの文字は字の箱の下にバッジ（[初出] [唯一]）を付けた小さいタイル、1 年以上ぶりの文字は横長のカードで、字の箱の右にバッジ「N年Mか月ぶり」と「P話ぶり・Q回目」、その下に「『シリーズ』第N話「サブタイトル」(YYYY.M.D)以来」を出す。badge は CSS で色分け（初出 = 黄、唯一 = ピンク、N年ぶり = 青）。ビルドの時点で解禁前の話も節を作り、解禁時刻つきの枠（`.subtitle-char-info-guard[data-reveal-at]`）にして、解禁されるか閲覧者が先の題を見る設定にするまで節ごと隠す（`subtitle-embargo.js`）
4-1. **サブタイトルの偏差値カード**: サブタイトル文字情報の文字のタイルの下に、文字数・漢字率・記号率の 3 枚のカードを出す（`SubtitleMetricStats`）。カードの作りと偏差値のゲージはパート尺偏差値と同じ（`HensachiGauge`。偏差値 25〜75 の幅、中央の線が 50、背景に同じ範囲の分布）で、指標ごとに、この話の値と、シリーズ内・歴代全体それぞれの順位と偏差値を出す。母集団と数え方は歴代サブタイトル統計のページと同じ（`SubtitleStatsRepository.GetTitleMetricsByEpisodeAsync`。本線の TV シリーズのサブタイトルのある話。文字数は空白を除いた字数、漢字率は漢字と「々」の数 ÷ 文字数、記号率は記号・句読点・絵文字・その他の字の数 ÷ 文字数）。順位は値の大きい順で、同じ順位の話がほかにもあるときは話数を「同率 N 話」と添える。範囲の中の値が全部同じで偏差値が求められないときは、ゲージに印を出さず数字を「—」にする。スピンオフの話には出さない
5. **サブタイトル文字統計**: `episodes.title_char_stats` JSON の `length`（書記素数・コードポイント数・ユニーク書記素数・空白数）と `categories`（漢字 / ひらがな / カタカナ / 英字 / 数字 / 記号 / 句読点 / 絵文字 / その他）をテーブル化。JSON が NULL / 異常値のときは黙ってフォールバック
6. **パート尺偏差値**: `EpisodePartsRepository.GetPartLengthStatsAsync` を直接呼び出し、AVANT / PART_A / PART_B のシリーズ内および全シリーズ横断（歴代）の順位・偏差値を表示。Episodes エディタと同じ計算ロジック（MySQL のウィンドウ関数 `RANK / AVG / STDDEV_POP`）
7. **主題歌**: `episode_theme_songs` から OP / ED / 挿入歌（最大 OP 1 + ED 1 + INSERT 複数）を取り出し、`song_recordings` → `songs` を JOIN で引いて表示。並びは劇中順を表す `seq` の昇順が第 1 キーで、同じ枠が本放送と円盤・配信で差し替えられている（`is_broadcast_only=0` / `=1` の 2 行並立）ときは先に流れた本放送限定行を先に置く。`is_broadcast_only=1` 行は「（本放送のみ）」マーカー付きで併記
7-2. **BGMリスト**: `episode_uses` のうちサイトに出す行（`episodes.is_uses_published = 1` の回の `is_listed = 1` の行）を、パートの表示順 → パートの中の使用順に、1 行 1 枚の横に細長いカードで並べる（`EpisodeGenerator.BuildEpisodeBgmList`）。カードの並びは、通し番号（アバンタイトルから最後まで続けて振る。枝番の行は「5-1」）・M ナンバー・メニュー・初出盤のトラック（「盤の略称-Tr.N「トラックタイトル」」。商品詳細の該当トラックへリンク）・その回で流れた長さ・再生ボタン。パートはカードの列の間の区切りで示す。劇伴のカードは全体が劇伴詳細（`/bgms/{作品}/`）のその曲のカードへのリンク、歌のカードは全体が楽曲詳細へのリンクで、歌のカードは M ナンバーの位置に種別を出す。作曲・編曲は役職の札で出し、劇伴の行の過半が同じ顔ぶれなら見出しの下に 1 回だけ出して、違う行にだけその行の札を出す。再生ボタンは初出盤の配信音源を鳴らし（無ければ音源のある最古の盤。劇伴詳細と同じ決め方）、押した行からリストの終わりまで続けて再生する。収録盤は `BgmCueRecordingsLoader` が読む（劇伴詳細と共用）。
8. **クレジット階層**: `credits.scope_kind = 'EPISODE'` のクレジット（OP / ED）について、`Card → Tier → Group → Role → Block → Entry` の階層を構造保持で HTML 化。Entry は 6 種別（PERSON / CHARACTER_VOICE / COMPANY / LOGO / TEXT / BLANK）に対応:
   - `PERSON`: `person_aliases.display_text_override` 優先、なければ `name`
   - `CHARACTER_VOICE`: 「キャラ名義（CV: 声優名義）」形式
   - `COMPANY`: 屋号
   - `LOGO`: `[屋号#CIバージョン]` のテキスト表現
   - `TEXT`: フリーテキスト退避口
   - `BLANK`: 空きの升（参照列はすべて NULL）。複数列のブロックで、画面の並びの途中に何も書かれていない升（2 列の左の列だけが 1 行長く、右の列の同じ高さが空いているときなど）の位置を埋めて、後ろのエントリの列を画面どおりにそろえる。表では空の升として描き（筆頭の会社の下の字下げも付けない）、人物・会社・役職の関わりや主要スタッフの集計には数えない。役職テンプレートの `{PERSONS}` などの名前の並びにも出ない
   - `affiliation_company_alias_id` / `affiliation_text` は小カッコ所属表記。両方あるときは屋号へリンクしたまま `affiliation_text` の文字を出す（正式な屋号名義に紐付けつつ、その画面だけの表記を残す。例：所属 ABC・表記「ABCアナウンサー」）。名前の前に屋号を置く組み方（`affiliation_layout = PREFIX`）でも同じで、一括入力では `(屋号 / "テキスト")`、PREFIX の左セルでは `屋号 / "テキスト"` と書く
   - `is_broadcast_only=1` のエントリは「（本放送のみ）」マーカー付き
   - `credit_role_blocks.col_count` は CSS Grid `grid-template-columns: repeat(N, ...)` でカラム数として反映
9. **前後話ナビ**: 同シリーズ内の前後話（series_ep_no ベース）へのリンク

#### D. テンプレートとスタイル

- テンプレートエンジン: Scriban（`Templates/*.sbn`）
- 共通レイアウト: `_layout.sbn`（ヘッダ・フッタ・パンくず・canonical タグ・OGP メタ等を吸収）。404 以外の全ページの head に `<meta name="robots" content="max-image-preview:large">` を出し、検索結果と Google Discover で OGP カード（1200×630）を大きく出してよいと伝える
- 行・カード全体を覆う透明なリンク（`.entity-row-link`・`.bgms-card-link`・`.songs-card-link`・`.person-song-card-link`、エピソード詳細のスタッフの組み合わせの年表の点）は、中に画面に見えない名前（`<span class="visually-hidden">`）を持ち、それがリンクの文字（読み上げと検索エンジンへのアンカーテキスト）になる。aria-label は付けない
- レンダリングは 2 段階: 各 Generator が「コンテンツテンプレ」を model でレンダリング → 結果 HTML を `LayoutModel.Content` に詰めて `_layout.sbn` を再レンダリング
- スタイル: `wwwroot/assets/site.css` 1 ファイル。CSS フレームワーク不採用、最低限の素朴スタイル。CSS 変数で色を管理
- 区画ごとの CSS（`Rendering/CssBundler.cs`・`Rendering/CssBundlePlan.cs`）: 書くのは site.css 1 本だが、ページが読むのは、ビルドが site.css から作る区画ごとの CSS（`/assets/css/{区画}.css`）。区画はトップ・作品（作品一覧・作品詳細・各話・エピソード一覧）・人と会社・キャラクター・音楽と商品・統計・コラム・記念日・書体・案内（about など・404）の 10 本で、テンプレート名から `CssBundlePlan` の表で引く。区画の CSS にはその区画のページで当たりうる規則だけを、site.css の順番のまま入れる。
  - 作り方：各ページを描いた後、最終の HTML（ページの中の script を含む）に出る語と、そのページが読む JS（`/assets/○○.js`）の語を、区画ごとに集める。区画ごとに、セレクタの要る語（`.class`・`#id`・`[属性名`・各複合セレクタの頭のタグ名）が全部その区画の語にある規則だけを残す。疑似クラス・疑似要素と `:not()`・`:is()`・`:has()` などの引数は要る語に数えない。HTML か JS に `-` で終わる語（`'data-hide-'` のように、JS がつなげて class・属性名を作る頭）があれば、その語で始まる class・id・属性名はあるとみなす。ブラウザが自分で足す要素（`tbody` など）と、操作でブラウザが付ける属性（`open`）は、どの区画にもあるとみなす（`CssBundlePlan.AlwaysPresentWords`。外のスクリプトが足す要素に site.css で見た目を付けるときもここに足す）。規則の順番は変えないので、残った規則どうしの効き方は site.css と同じになる。
  - 点検：ビルドの始め（DB を読む前）に、site.css からコメントを除き規則に切り分ける。切り分けた規則を元の順につなぐとコメントを除いた site.css とバイト単位で一致するかを確かめ、合わなければ（または相対の `url()` があれば）、全ページが全部入りの site.css を読む形で続ける（テストビルドでは警告、本番では知らせ）。
  - 版の印：区画の CSS の URL の `?v=` は site.css・JS の語・区画の表・処理の版（`CssBundler.AlgorithmVersion`）から作るので、ビルドの前から決まり、ページは最初から正しい URL で書ける。データやテンプレートの変化で区画の中身が変わっても印は変わらないので、同じ印のあいだは区画の語を前回の控えとの和にして減らさない。古い区画の CSS を持つ端末でも、それまでにあった部品の見た目は崩れない（初めて使われた部品だけが、Cache-Control の 5 分のあいだ見た目を欠くことがある）。
  - 控え：出力の隣の `{出力ディレクトリ}.css-bundles.json` に、版の印・区画ごとの語と大きさ・テンプレートごとの見本の URL を残す。`--page` のピンポイントビルドは控えの語に今回の分を足して区画を作る。控えが無い・読めない・印が違うときは、テストの出力では全ページを全部入りの site.css で描き（控えは書かない）、本番の出力では止める（全体のビルドを流す）。
  - ログ：区画ごとの大きさ（圧縮前・gzip）と前回からの増減、語を集めた時間を出す（行の頭は「CSS 区画：」）。版が同じなのに区画が小さくなったとき、版が変わって 3 割以上小さくなったときは「CSS 区画の知らせ：」の行を出す。
  - 表に無いテンプレートのページは全部入りの site.css を読む（テストビルドでは警告、本番では Info）。App.config の `CssBundles=false` で、全ページが全部入りの site.css を読む形に戻る。`/assets/site.css` 自体は今までどおり出力に置く（キャッシュに残る古い HTML と、precure.news の写しの元のため）
- JS の出し分け（`Rendering/ScriptPlan.cs`）: レイアウトの JS のうち、目次（`section-nav.js`。本文に id 付きの section が 2 つ以上）・件数バッジの並べ替え（`count-sort.js`。`count-sort-btn`）・クレジット表の列の幅そろえ（`credit-align.js`。`credit-section`）・発売までの日数（`release-countdown.js`。`data-release-date`）は、本文にその JS が扱う要素があるページだけで読む。扱う要素がレイアウトにある JS（検索・スマホのメニュー・共有・引用・サブタイトルを伏せる仕組み・閲覧状態・フォーカスの閉じ込め・配信音源の好み）は全ページで読む。App.config の `ScriptPlan=false` で、全ページで読む形に戻る
- かぎ括弧の入れ子: 曲名・サブタイトル・トラック名などを「」で囲んで出すとき、中に「」があれば内側を『』にする（例: 曲名「笑うが勝ち!」でGO! →「『笑うが勝ち!』でGO!」）。DB の文字列はそのままで、表示するときだけ変える（`TemplateRendering/JapaneseQuotes.cs`）。Scriban のテンプレートでは関数 `in_quotes`（`{{ t.Title | in_quotes | html.escape }}`）、コードでは `JapaneseQuotes.InQuotes`。役職テンプレ（`role_templates`）は、値を差し込む位置がテンプレの文字の「」の中かどうかを描画時に数え、中なら自動で変える（テンプレ側に指定は要らない）
- CSS・JS の読み込みはテンプレート関数 `asset_url`（`Utilities/AssetUrl.cs`）を通し、中身のハッシュから作った版の印を付ける（例：`/assets/site.css?v=2fd0d40cfe`）。中身を変えると URL も変わるので、ブラウザや CDN に古いファイルが残っていても新しいファイルが読み込まれる
- 静的アセットは `wwwroot/` 配下を出力ルートに丸ごと写す（`SiteBuilderPipeline.CopyStaticAssets`。大きさと更新時刻が同じファイルは写さない）
- 姉妹サイトのバナー（いえるかなクイズの `all-stars-banner.webp`、SHOWTIME の `showtime-banner.webp`。元は 1920×640）は、表示の幅（トップは最大 340px、フッターは 200px）に合う写しを `srcset` で選ばせる。写しは `all-stars-banner-400.webp`・`-680.webp`・`-1020.webp` と `showtime-banner-400.webp`・`-680.webp`（画面の密度 1〜3 倍向け。WebP の画質 82）。トップのバナーはスマホの最初の画面でいちばん大きい要素なので、先に読ませる（`fetchpriority="high"`）。元の画像を差し替えたら、写しも同じ幅で作り直す
- 「時点」の書き添え（「『作品名』第N話(日付)時点」）は、統計のページとエピソード詳細の順位・通算回数にだけ出す。人物・キャラクター・企業・団体・ユニット・クリエイターの一覧・プリキュア一覧には出さない。
- サイトマップの更新日（lastmod）は、各ページの中身の印を前回のビルドと比べて、変わったページだけ進める（`Utilities/SitemapLastmodManifest.cs`）。エピソード詳細のうち、ほかの回のデータで毎週変わる部分（歴代記録のバッジ・スタッフの通算回数・パート尺の順位・サブタイトルの文字の初出など）は `<!--volatile-->` 〜 `<!--/volatile-->` で囲み、印を取るときだけ伏せる（`Utilities/StableContentHash.cs`。表示は変わらない）。見た目と速さの直しで変わる部分も、印を取るときだけ伏せる。伏せるのは、head の CSS・JS・書体の読み込み（`<link rel="stylesheet">`・`<script src>`・Google Fonts の URL）、版の印 `?v=…`、画像の `srcset`・`sizes`・`loading`・`fetchpriority`・`decoding`、自前の画像（`/assets/`・`/subtitles/`・`/font-samples/`）の `src`。CSS の区画分けや画像の写しのように、データが変わらない直しで全ページの更新日が進み、検索エンジンが更新日を信じなくなるのを防ぐため。更新日は情報が変わったときだけ進める。印を取るのは、本文の字、情報を運ぶ属性の値（リンク先・meta の名前と中身・画像の代わりの文・注釈・日時・外の画像や動画の指し先・読み上げの文）、構造化データだけで、タグの組み方・class・style・ページ内の CSS と動きのスクリプト・コメント・空白の並び（改行の種類・字下げ・空行）は印に入れない。項目を足したときは字が増えるので更新日が進む。head の link は、正規の URL（canonical）と別の形の同じページ（alternate）だけを情報に数え、アイコンなどの link は数えない。コラムのページ（`/articles/{slug}/`）の更新日は原稿の前置きの日時で決める（`updated` があればその日の 8:30、無ければ公開日時 `date`。`PageRenderer.DeclareLastmod`）。ほかのコラムを出しても進まない。コラムの「ほかのコラム」と「前後の記事」は、新しいコラムを出すたびに変わる案内なので `<!--sibling-nav-->` 〜 `<!--/sibling-nav-->` で囲み、中身の印から伏せる（新しいコラムを出しただけで、全コラムを IndexNow へ送らないため）。コラムの一覧（`/articles/`）の更新日は、ほかのページと同じく中身の印で決まり、コラムが増えると進む。エピソード詳細のサブタイトルの偏差値カードは、その話の値を囲みの外に置いて印に入れ、毎週変わる順位と偏差値だけを囲みの中に置く。印はページを書くときに手元の HTML から取る。伏せ方の版（`StableContentHash.Version`）を控え（`{出力ディレクトリ}.lastmod-manifest.json` の `$version`）に残し、版の違う初回は一つ前の版のしかたの印で前回と比べ、中身の変わったページだけ更新日を進めて、控えの印を今の版に取り直す。更新日が進んだページの一覧は出力ディレクトリの隣の `{出力ディレクトリ}.lastmod-changed.json` に書き、IndexNow へ送るページはこの一覧に載っているものだけにする。本番の出力では、一覧を上書きせずに足していき（その時点の出力に無いページは外す）、本番に上げて IndexNow へ送り終えたら空にする。ドライランだけの回が控えを進めても、次に本番へ上げる回でそのページを送れるようにするため。テスト出力では、ビルドのたびに上書きする。
- 出力の書き出し（`Pipeline/OutputWriter.cs`）: 出力ディレクトリを空にしてから作り直すのではなく、前回の出力を残したまま「中身が変わるファイルだけ書き、今回書かなかったファイルを最後に消す」。HTML・JSON・XML・テキストは同じ場所に同じ中身のファイルがあれば書かない。書いたファイルの中身の MD5 は、書く時に手元のバイト列から取り、ビルドの終わりに出力の隣の台帳（`{出力ディレクトリ}.files.json`。出力の外なのでデプロイされない）へ大きさ・更新時刻と一緒に残す。次のビルドは、ファイルの大きさと更新時刻が台帳と同じなら既存のファイルを読まずに MD5 どうしを比べ、違うファイル（台帳の外で書き換えられたもの）と台帳に無いファイルだけを読んで比べる。sitemap の lastmod の判定と `--deploy` の差分の判定（S3 の ETag と比べる手元の MD5）もこの MD5 を使い、書いたファイルを読み返さない。`--page` のピンポイントビルドは前回までの台帳に今回書いた分を重ねる。詳細ページを 1 件ずつ作る Generator（人物・ユニット・エピソード・歌・音楽商品・企業/団体・キャラクター・書籍・記念日）は、ピンポイントビルドで書かないページをモデルの組み立てごと飛ばす（`PageRenderer.IsTarget`）。作り置きから写す PNG は大きさと更新時刻が作り置きと一致すれば写さない（写すときは更新時刻を作り置きにそろえる）。出力ディレクトリに置くファイルはすべてこの窓口を通して記録し、全体ビルドの最後（SEO ファイルの後、`prune` セクション）に記録に無いファイルと空になったディレクトリを消すので、出力は空にしてから作り直したのと同じ集合になり、`--deploy` の孤児削除（ローカルに無い S3 オブジェクトの削除）がそのまま効く。`--page` のピンポイントビルドでは消さない。消す前に、出力のファイル・ディレクトリの名前の大文字小文字を今回記録したパスにそろえる（Windows のファイルシステムは大文字小文字を区別しないので、URL が大文字小文字だけ違う形に変わったページは前回の名前のまま中身だけ書き換わり、そのままデプロイすると S3 のキーが前回の形のまま残ってリンク先が 404 になるため。一時名を経由して付け替える）。あわせて、今回のどのページにも使わなかった OGP カードの作り置きも消す。ファイルの作成はウイルススキャン等で 1 件ごとの待ちが大きく、変わらない数千件を書かずに済ませるだけでビルドが大きく縮む
- 引用ボックス: シェアボタンを出す全ページの本文末尾（シェアボタンの直下）に「このページを引用する」（`_cite-box.sbn`）を置く。既定では閉じていて、シェアボタンの並びの最後の「引用」ボタンで開閉する（`cite-box.js`）。ページ名の無いトップページは、引用文のページ名にサイト名を使う。引用文は SIST 02 の Web ページの参照書式（`"ページ名". プリキュアデータベース precure.tv. URL, (参照 YYYY-MM-DD).`）と、百科事典系サイト向けの `{{Cite web |url= |title= |website= |accessdate= |language=ja}}` の 2 つ。参照日は閲覧した日なので HTML には仮の表記「YYYY-MM-DD」を置き（ビルド日は入れない。入れると日が変わるだけで全ページが変わる）、`cite-box.js` が閲覧日に差し替えてコピーボタン（クリップボード＋トースト）を担う。運営情報系ページ（`SuppressShareButtons`）には出さない
- 共有ボタンと引用ボックスの URL：今のアドレスに `#` の後ろ（並べ替え・絞り込み・タブの状態や節へのアンカー）があれば、共有ボタン（X・Bluesky・Misskey・Facebook・はてなブックマーク・LINE）の行き先、「URL をコピー」でコピーする URL、引用文の URL に付ける（`share-buttons.js`・`cite-box.js`）。テンプレートが埋めたページの URL を、押す直前・開いたとき・コピーのときに「ページの URL＋今の `#`」に差し替える（はてなブックマークは URL をパスに埋めるので `#` を `%23` にする）。`#` が無いときはテンプレートのまま。共有先のカード（OGP）と canonical は変わらない。
- サイトの書体: 本文・見出しは、端末に入っている書体を先に当てる（`site.css` の `--font-base`）。iPhone・iPad・Mac はヒラギノ、マウスで操作する端末でヒラギノの無いもの（Windows など）は Google Fonts の Noto Sans JP、スマホ・タブレットでヒラギノの無いもの（Android など）は端末の書体（Android は Noto Sans JP と同じ設計の Noto Sans CJK）。Noto Sans JP に無い字（中国のスタッフの名前の簡体字など）は、書体の並びで次に置いた同じ設計のゴシックの Noto Sans SC で出す。どの書体の CSS をどのページで読むかは `Rendering/WebFontPlan.cs` が本文から決める。Noto Sans JP（＋その字のあるページだけ Noto Sans SC、ギリシャ文字の指定のあるページだけ Noto Sans）はマウスで操作する端末だけで読む。ブランド書体の Kiwi Maru と数字の DotGothic16 は、出す文言の字だけに絞って読む（Google Fonts の `text=`。字は `WebFontPlan` の一覧の文言とサイト名から取り、トップのページではビルド情報の行の字も加える）。Kaisei Decol（コラムの学習ノートの札・404 の見出し）と Shippori Mincho（統計の字の図）は、その要素のあるページだけで読む。CSS は `_layout.sbn` のスクリプトが `<link>` を足して読むので、画面の表示を止めない（届くまでは端末の書体で出る。スクリプトが動かない環境では `<noscript>` で全部を読む）
- OGP カード（`Rendering/OgCardRenderer.cs`）: 1200×630 の PNG をビルド時に描く。骨格は「左端 20px の色帯（種別の色。エピソード・シリーズ・統計はピンク、人物は青、声優は緑（歌手と、音楽のクレジットだけの方は音楽の紫）、プリキュアはイメージカラー〔見える濃さに寄せる〕、それ以外のキャラは藤色、音楽は紫、書籍は橙）→ 右上の透かし（エピソードは「第N話」と作品名、シリーズは放送開始年、人物は主な役職〔TV の OP にクレジットされた役職 → 映画の OP → 担当話数が最多。歌手は「歌」〕、役職は区分〔本編の役職は「スタッフ」、音楽の役職は「ミュージック」〕、キャラクターと歌は出身作品、記念日は月日）→ 本文 → 右下にサイト名と基準点の注記」。左下 340×80px は X がドメイン名を重ねるので空ける。組み方は 3 つ：人物・キャラクターの「プロフィール」（見出し → 人物は役職ごとの作品と曲、キャラクターは声優と登場作品 → 初参加・初登場）、エピソード・楽曲・作品の「疎」（見出し・補助行・事実行だけ。入り切らないときだけ見出しと事実行を段階的に小さくする）、それ以外の「高密度」（識別子・数・帯グラフ・事実行）。文字は HarfBuzz（`OgTextShaper`）で組み、カーニング（kern）と詰め（palt）を効かせる。kern と palt の両方を持つ書体だけ OpenType 機能に任せ、どちらかを欠く書体（詰めの機能を持たない写研由来の A-SK 書体、palt だけのフォントワークスの書体）は字形のインク幅から送りを決める字面詰めにする。ワードマークの Kiwi Maru はブラウザと同じ見た目にするため詰めない。見出しと左上の前置きの書体は、欧文（半角の英数字と記号、ラテン文字の拡張、英数字に接する欧文の引用符）を `OgCardLatinFont` の書体で、和文の書体に字形の無い字を `OgCardFallbackFont` の書体で組む（文字列を書体ごとの断片に切り分けて続けて並べ、縁取りは全部の断片ぶんを描いてから塗る。欧文の書体で組む半角のアポストロフィは「’」）。本文・数字・注意書き・事実行の頭のラベル（役職名など。`OgCardLabelFont`）・透かしの書体は、見出しと別の書体を指定したときは英数字までその書体の字で組む（注意書きは初代のエンドクレジットを模した石井ゴシックの斜体。ラベルと透かしの絵文字だけは `OgCardEmojiFont` で組む）。作品ごとの書体とワードマークは差し替えない。説明文・リード文は文章として折り、和文はどの字の間でも折って行を幅いっぱいまで詰め、欧文の単語の途中・数と単位の間・禁則の位置だけを避ける。見出しが 1 行に収まらないときは、折り返しより先に詰める。ただし標準の組み（パンくず・見出し・説明文）と高密度の組みの振り仮名の無い見出しは、まず等幅のまま言葉の切れ目で 2 行に折ることを字の大きい順に試し、説明文が切れず（標準）、中身がフッタの線より上に収まって事実行も切れない（高密度）ときはその 2 行で組む（下が空くカードを詰めた 1 行にしない）。切れ目は空白・記号の後ろと文字種の境目だけで、数とその前後の字の間・副題を囲む波ダッシュの内側・区切りの斜線の前では折らず、2 行目が本文の幅の 2 割に満たない折り方はしない。見出し書体にコンデンス版（`OgCardTitleCondensedFonts`。UD新ゴ コンデンス90〜50 など）があれば広い順に書体を差し替え、無い書体（作品ごとのサブタイトル書体・透かし）は長体を 2% 刻みで 50% まで試す（収まるかどうかは出力に使う折り返しそのもので判定する）。右上の透かし（脇の作品名を含む）も、下限のサイズで収まらなければ折る前に同じ長体で詰める。透かしか見出しの書体指定を持つカードは、事実行が無くても疎の組み方で組む。エピソードのサブタイトルは作品の書体の表（`series_font_usages` のサブタイトルの行 → `fonts.render_font_name`）の書体名（「FOT-ハミング ProN B」のように重さまで含む Windows の書体名）で組む。書体はまずこの PC の書体ファイルの索引（`InstalledFontIndex`。name テーブルを読み、日本語名・英語名・族名＋スタイル名で引く。Windows の書体一覧に出ないモリサワの書体も引ける）、次に Windows の書体一覧で探す。どの経路で引いた書体も、その name テーブルに頼んだ名前（全名称・族名・族名＋スタイル名）があるかを照らし、無ければ使わない（書体一覧は同じ族の別の書体を返すことがある）。引けない書体を指すカードは描かない。出力に前回の画像があればそれを残し、無ければカードなし（既定の OGP 画像）にして、書体名ごとに警告を出す（既定の書体に差し替えた画像で、前回の画像を上書きしない）。書体の表の描く書体名がどの経路で引けるかは、ページの生成の裏で調べ、OGP カードの描き上がりの後にログに出す。ルビは本文の書体で、地の文と同じ率で長体にし、地の文より広ければ地の文の幅まで圧縮する（ルビが行の長さに影響しない）。エピソードのサブタイトルは本編のテロップの体裁（`TitleTelopStyle`）で描く。サブタイトル欄のテロップ画像と同じ描き方（作品の装飾が無ければ白い字に黒フチと影。作品の書体・装飾・振り仮名の組み方、回ごとの字の傾き。`TitleRubyProfile`）で、決まった字の大きさ（80px。どの回も仮想ボディの高さをそろえる）の 1 行に描いて置く（放送の改行はせず、行と行のあいだは字の大きさの 4 分の 1 空ける。装飾の太さ・ずれ・ぼかしは字の大きさに対する比のまま、外へ広く広がる光〔光彩と、ぼかしが字の大きさの 0.03 以上のフチ・影〕は広がりを半分にする。行ごとに色の組を持つグラデーション〔`lineColors`〕は放送の行ごとに描き分けてその行の色をかける。本文の幅を超える題は長体で収める）。装飾の無い作品は、白い字に黒フチ（字の大きさの 0.048）と右下への黒い影（0.037）を付け、振り仮名はサブタイトル欄のテロップ画像と同じ作品ごとの組み方で、親字とひとまとまりの同じ体裁で描く。企業・団体・ユニット・役職も人物と同じプロフィール組み。人物と企業は、役職ごとに 1 項目で、見出しが役職、値がその役職で関わった作品の並び（声の出演も 1 項目で、作品ごとに演じた役を添える）。項目はメインスタッフかオープニングの役職（と声の出演）を先に置き、同じ段の中は担当した話の多い順。項目の中の作品は主に担当した TV の作品（作品全体のクレジットか、半分以上の話）を放送順に、それ以外を話の多い順に並べ、3 話以下の担当には話を添える。入りきらない作品は後ろから落として「ほか」と添える（`OgCardFactLine.Items`。行は作品名・曲名の切れ目でだけ折る）。担当した話数・本数・曲数と基準点の注記は、この 5 種のカードには出さない。基準点の注記（「『作品』第N話(日付)時点」）を右下に出すのは、統計のカード（歴代記録・エピソード尺統計・サブタイトル統計）だけ。一覧のカード（歴代キャラクター・作品ごとのその他のキャラクター・歴代プリキュアオールスターズ・クリエイターの一覧と音楽の役職）には出さない（放送のたびに日付が変わり、カードが毎週描き直しになるため。ページの本文には出す）。人物の曲は曲での役職（歌・作詞・作曲など）ごとに曲名を並べる。本人名義で歌った録音があり、本編に主な役職（メインスタッフかオープニングの役職）が無い方は歌手として、曲の項目を先に、声の出演を後ろに置く。企業は下端に所属の人物と初参加、キャラクターは登場作品を出番の多い順に 1 項目、ユニットはメンバーと歌った曲、役職は「〜を担当した方々」の 1 文と別称・初出を載せる。年表の棒は出さない。記念日の日付のカードは、できごとをページのカレンダーと同じ順（キャラクターの誕生日 → 映画 → クリエイターの誕生日 → TV）に 1 件 1 行で入る行数まで並べ、残りを「ほか n 件」にする（見出しと同じ月日の透かしは置かない）。歌のカードは、表のクレジット（作家・歌い手）のあとに空きがあるだけ、曲と筆頭バージョンの音楽クレジット（演奏・エンジニアなど。盤の表記のまま）を続ける（`OgCardSpec.SupplementalFacts`。表のクレジットから半行空けた別の段に、標準の字の大きさで入る分だけ。演奏系の役職名の頭には楽曲詳細の役職バッジと同じ絵文字）。絵文字は `OgCardEmojiFont` の色つきの書体で組む。ホームは肩書き・サイト名のすぐ下にタグラインを `StatementFontFamily` の書体（マティスえれがんと EB）で立てたまま本文色で 1 行添え、その下にトップの統計タイルの数（TV〔作品の数と話の数を 1 つの札に〕・映画／プリキュア・キャラクター・歌／クリエイターの人物と企業・団体）を 3 段で大きく並べる。1 つの札の値に数と単位の組が 2 つ以上あるとき（トップの「TV 24作 1109話」）は、組ごとに数を大きく、単位を小さく描く。注意書き系（標準の組み）の本文は `OgCardNoticeFont` の書体で、`OgCardObliqueDegrees`（度）を指定すれば機械的な斜体にする（0 なら立てたまま）。見出しとタグラインには細めの白フチ（角丸）を付ける。歌は作詞・作曲・編曲・歌をサイトの楽曲バッジと同じ色で同じ段に。商品は透かしに所属作品、大きな数は出さず、事実行を意味のまとまりごとに行を分けて同じ小さな字で並べる：1 行目に発売・品番・価格・枚組（2 枚以上の盤だけ）、2 行目に「初出 n曲」（この盤で初めて世に出た歌・劇伴の数）・トラック数・収録時間（無い項目は詰め、3 つとも無ければ行ごと出さない）、3 行目から劇伴の作曲者・内訳。まとまりの最初の項目は行の頭から始め（`OgCardFactLine.StartsNewLine`）、項目の途中では折らず、1 行に収まらないときだけ項目の切れ目で次の行へ送る。題は空白（語の切れ目）で折ることを先にし、空白で区切った 1 かたまりが 1 行に入らないときに限ってその中で折る（`OgCardSpec.TitleBreakAtSpaces`）。2 行にどの字の大きさでも入らない題は、いちばん小さい字のまま 4 行まで折って全部出す（`OgCardSpec.TitleOverflowMaxLines`）。数が無くても高密度の組みのまま描く（`OgCardSpec.KeepDenseLayout`。数も帯も無いカードは疎の組みに回るが、商品は見出しの組みを変えない）。書籍は透かしに関連作品、事実行に発売・ISBN・出版社・クレジット。映画は各話カードと同じ疎の組み。字の大きさは組み方によらず同じ大きさから始め（見出し 64px、事実行・リード文・数は等倍。ホームのワードマークと数だけは大きく）、空きがあっても大きくしない。入り切らないときだけ、見出しは長体のあとで、事実行は等倍から段階的に小さくする。流し込みの事実行は項目（役職と担当者）をひとまとまりにして行をまたがない。透かしと見出しは重ねない（数を持つ高密度の組みは透かしを一回り小さくし、脇の作品名は前置きを避けて置く）。劇伴（作品ごと）は見出しを作品名、透かしを開始年、数を曲数・バージョン数・音源の収録時間にし、作曲・編曲を役職色で並べる。索引・統計・ランディングの「数だけのカード」（`IsNumbersOnly`）は、数の下にカード用のリード文（`Subtitle`）を注意書きの書体の斜体で添えて全体を上下中央に据える。載せる数はページの中身を語るものだけで、集計対象の話数や項目数のようなサイト側の都合の数は出さない。カードのリード文は「何が載っているか」と「何に使えるか」を言い切る 2 文（問いかけは使わない）、meta description は言い切りの文で、人を指す語は「声優さん」「方々」にする。カードを指定しないページの既定のカードは、カード用の文（`LayoutModel.OgLead`）があればそれを、無ければ meta description を本文に載せる。個別ページの meta description は「名前を先頭に → 何のページかを一文で → クレジットは『役職：名前』の表記（敬称略）→ 何をまとめたページか」の順（各 Generator の `Build*MetaDescription`）。画像の作り置き（`OgCardCacheDir`。`OgCardStore`）は 2 段で持つ。1 段目は索引（`index.json`）で、描画コードの印（`OgRenderSourceStamp`）・描き方の版（`OgCardRenderer.CardRenderVersion`）・サイト名・設定の書体のファイル名・カードの材料一式（`OgCardSpec` の JSON。載せる文字・色・年表・使う書体名まで含む）から作った鍵（`OgCardRenderer.CacheKey`）から、描いた画素のハッシュを引く。2 段目は画像で、画素のハッシュのファイル名で置く。索引に同じ鍵があれば描かずに、その画像を出力へ写す。鍵が無いカードは画素まで描き（`OgCardRenderer.Draw`）、同じ画素の画像がすでにあれば PNG を書かずに索引の行だけを足す。描画コードを変えると鍵がすべて変わるので全カードを描くが、絵が変わらないカードは同じ画像を使い続けるので、出力のファイルも変わらない。描くカードは、ページの生成の流れから切り離して論理コア数まで同時に描き（`PageRenderer.RenderOgCard` は URL だけを先に返す。同じ鍵のカードは 1 度だけ描く）、全ページの生成の後の工程 `og_cards`（`WaitForOgCardsAsync`）で全部の描き上がりと出力への写しを待ってから、出力の走査と掃除に進む。書体はファイルの中身ではなく名前で見る（同じ名前のファイルを差し替えても描き直さない）。描くのに要る書体が引けないカードは、同じ鍵の作り置きがあればそれを使い、無ければ描かずに前回の画像を残す（書体を入れた次のビルドで描かれる）。索引の行には最後に使った日を持たせ、全体ビルドの最後に、14 日使われなかった行と、どの行からも指されない画像を消す（使わなかった鍵をその場で消すと、中身の違うコードのビルドどうしが互いの作り置きを消し合う）。`--refresh-og` は作り置きを使わずに描き直す（`--page` と併用すれば対象のページだけ）。カードの見出しに載せるエピソードのサブタイトルは、装飾を画素で重ねるので描くのに 1 つ数秒かかる。そこで装飾を描いた結果（画素と、置くときの基準の値）を、カードとは別の作り置き（`TelopImageCache`。置き場は `TelopPieceCacheDir`）に置く。鍵はテロップの描画コードの印（`TelopRenderSourceStamp`。`OgCardRenderer.SubtitleTelop.cs`・`OgCardRenderer.Typefaces.cs`・`OgTextShaper.cs`・`SubtitleTelop*.cs`・`TelopRaster.cs`・`TelopImageCache.cs`・`InstalledFontIndex.cs` の内容ハッシュ）・描き方の版（`OgCardRenderer.TelopRenderVersion`）・SkiaSharp のバージョン・文字列・書体名・組み方・字の大きさ・既定の見出し書体のファイル名から作る。カードの組み方のコードは鍵に入らないので、そのコードを変えてカードを描き直すときも装飾は描き直さない。画素は PNG にせず、そのまま可逆圧縮して置く（PNG は半透明の画素が丸めで変わる）。指定の書体が無く既定の書体で描いた装飾は作り置きに入れない。使った作り置きは更新時刻を今の時刻にし、全体ビルドの最後に 14 日使われなかったものだけを消す（中身の違うコードのビルドどうしが互いの作り置きを消さない）。1 回のビルドで、使った作り置きの最初の 3 つは描き直して画素を突き合わせ、違っていたら警告を出して描き直したほうに置き換える（書体ファイルの差し替えなど、鍵に入らない理由で絵が変わったことに気づくため）。`--refresh-telop` はこの作り置きも使わずに描き直す。`--og-cards <一覧.json> <出力先>` は、他のサイト（precure.news）の OGP カードを同じ描き方・同じ書体で描く起動方法（`OgCardBatch`）。一覧は `{ "brand": "フッタのサイト名", "theme": { …OgCardTheme… }, "cards": [ { "path": "2026/01/11/slug.png", "spec": { …OgCardSpec… }, "episode": "2026tv/37" } ] }` の形で、`episode` を持つカードは DB からその話を引いて作品名・話数とサブタイトル（本編テロップの書体・ルビ）を足す。`theme`（`OgCardTheme`）はカードの配色で、地のグラデーション 3 色（`background`）・アクセント（`accent`。見出し下の罫・数字・左端の色帯の既定）・ヒーロー調の見出しの色（`heroTitle`）・リードの色（`heroLead`）・罫線（`hairline`）を `"#rrggbb"` で持つ。省けば precure.tv の配色（`OgCardTheme.Default`）で、色が欠けているか読めない・地が 3 色でないときは止まる。既定の配色のカードの作り置きの鍵は配色を含まず、別の配色のときだけ配色を鍵に足す。出力先の PNG のうち一覧に無いものは消す

#### E. ログ・サマリ

ビルドの最後にコンソールへサマリが出力される:

```
== Build Summary ==
  Pages generated   : 1234
    home            : 1
    about           : 1
    series          : 31
    episodes        : 1201
  Warnings          : 5
  Elapsed           : 12.3 sec
```

警告は `BuildLogger.Warn` 経由で集計される。代表的な警告:
- `title_char_stats が未生成` のエピソード（Catalog 側でサブタイトル編集を再保存すれば再計算される）
- 役職マスタに無い `role_code` がクレジットで参照されている

---

## データベーススキーマ

##### 誕生日データモデル（persons / characters）

人物（`persons`）とキャラクター（`characters`）は誕生日を 4 カラムで保持する。生年は「不明」「判明・公開」「判明・非公開（本人スタンス尊重）」の 3 状態を表す必要があるため、`DATE` 1 本ではなく月日正規化＋生年＋公開可否で持つ（部分日付モデル）。

- `birth_year`（`smallint unsigned` NULL）… 判明していれば西暦。不明は `NULL`。`birth_year_visibility` が `PRIVATE` でも値の保持自体は可
- `birth_year_visibility`（`varchar(16)` NOT NULL 既定 `PUBLIC`）… `PUBLIC`＝サイト生成に生年・年齢を出す／`PRIVATE`＝本人スタンス尊重で生年・年齢を生成に出さない。CHECK 制約で固定
- `birth_month`（`tinyint unsigned` NULL、1–12）／ `birth_day`（`tinyint unsigned` NULL、1–31）… 誕生月日。`birth_year_visibility` に関わらず常にカレンダー／記念日の判定単位（月日一致）。`birth_day` があるなら `birth_month` 必須（CHECK 制約 `ck_*_birth_day_needs_month`）

記念日・カレンダーは「日本時間の今日の月日」と各エンティティの `birth_month` / `birth_day` の一致だけを見る。生年・年齢の表示は `birth_year_visibility = 'PUBLIC'` かつ `birth_year` 非 NULL のときのみ。プリキュアの誕生日はプリキュア本体（`precures`）ではなく、対応キャラクター（`characters`、`transform_alias_id → character_aliases.character_id` 経由で解決）側で保持する（`precures` は誕生日カラムを持たない）。

##### 没年月日データモデル（persons）

人物（`persons`）は没年月日を誕生日と同じく年・月・日の 3 カラムで持ち、「2016年」「2016年10月」のように一部だけ分かっている日付も表せるようにする（公開可否の列は持たない）。

- `death_year`（`smallint unsigned` NULL）… 没年（西暦）。存命・不明は `NULL`。値がある人物を「亡くなった人」として扱う
- `death_month`（`tinyint unsigned` NULL、1–12）／ `death_day`（`tinyint unsigned` NULL、1–31）… 没月日。`death_day` があるなら `death_month`、`death_month` があるなら `death_year` が必須（CHECK 制約 `ck_persons_death_day_needs_month` / `ck_persons_death_month_needs_year`）

人物詳細の「基本情報」に、誕生日の次の行として分かっている所までの没年月日（「2025年8月20日」「2016年10月」「2016年」。年だけのときは見出しを「没年」）を出す。ホームの「今日の記念日」では、亡くなった人の誕生日に年齢を添えない（`home-anniversary-data` の `by` を出さない）。記念日の日別ページの「YYYY年生まれ」は生年の事実なのでそのまま出す。Catalog の人物タブに没年月日入力欄（没年 NumericUpDown ＋「なし」チェック／月・日コンボ。「なし」は存命・不明）がある。

##### 外部リンク（persons）

人物（`persons`）は外部リンクを次の列で持ち、人物詳細の末尾「外部リンク」セクションに、値のある列だけをバッジとして表の順に並べる。Catalog の「クレジット系マスタ管理」の人物タブに、列ごとの入力欄がある。企業（`companies`）も `affiliation_url` を除く同じ列を持ち、企業詳細に同じ並び・同じバッジで出す（企業タブに入力欄がある）。

| 列 | バッジ（枠の色） | 中身 |
|---|---|---|
| `official_url` | 公式ページ（グレー） | 本人の公式サイト |
| `affiliation_url` | 所属先（青） | 所属先（事務所・会社・楽団など）のサイトにある本人のプロフィールページ。本人の公式サイトとは別に持ち、両方ある人物はどちらも出す。所属先が変わったらこの列だけを書き換える |
| `link_collection_url` | リンク集（緑） | lit.link・linktr.ee などのリンク集のページ |
| `x_url` | X (Twitter)（黒） | X のプロフィール |
| `x_sub_url` | X (Twitter) 2（黒） | 2 つ目の X のプロフィール（言語違いのアカウントなど） |
| `bluesky_url` | Bluesky（青） | Bluesky のプロフィール |
| `instagram_url` | Instagram（ピンク） | Instagram のプロフィール |
| `youtube_url` | YouTube（赤） | YouTube のチャンネル |
| `blog_url` | ブログ（橙） | note・tumblr・アメーバブログなどのブログ |
| `pixiv_url` | pixiv（水色） | pixiv のユーザーページ |
| `portfolio_url` | ポートフォリオ（紫） | ArtStation・Behance・carrd などの作品集のページ |
| `wikipedia_url` | Wikipedia（薄いグレー） | 本人の Wikipedia 記事。並びの最後に出す |

##### プロフィールの出典（entity_sources）

人物・企業・キャラクターのプロフィール（読み・誕生日など）をどのページ・どの本で確かめたかを、1 行 = 1 人物・1 企業・1 キャラクターのどれか × 1 ページで持つ。プロフィールの値は出典（本人の公式サイト・所属先の本人ページ・本人の会社のサイト・公式の本など）で確かめたものだけを入れ、その出典をここに記録する。Wikipedia は出典を探す手がかりにだけ使い、出典としては記録しない（記事へのリンクは `wikipedia_url` で出す）。

| 列 | 型 | 説明 |
|---|---|---|
| `source_id` | INT PK AUTO_INCREMENT | 主キー |
| `person_id` / `company_id` / `character_id` | INT NULL FK → `persons` / `companies` / `characters` | 対象。どれか 1 つだけを持つ（CHECK 制約）。外部キーは RESTRICT（出典のある人物・企業・キャラクターは、出典を消してから物理削除する。削除は論理削除なので普段は当たらない） |
| `display_order` | SMALLINT UNSIGNED | 対象ごとの並び順（脚注の番号の順） |
| `supports` | SET | この出典で裏付ける項目。人物は `KANA`（読み）・`BIRTH`（誕生日）・`DEATH`（没年）、企業は `KANA`・`FOUNDED`（設立）・`DISSOLVED`（解散）・`MEMBERS`（メンバー）、キャラクターは `KANA`・`BIRTH`・`SCHOOL`（学校）・`SCHOOL_CLASS`（学年・組）・`FAMILY_BUSINESS`（家業。学校からここまではプリキュア情報の欄） |
| `source_kind` | ENUM('WEB','BOOK') | 出典の種類。`WEB` は Web のページ、`BOOK` は本。既定は `WEB` |
| `page_title` | VARCHAR(512) | Web のページは、ページタイトル（ページの `<title>` を一字一句そのまま）。本は書名（表紙の題の形） |
| `section_title` | VARCHAR(256) NULL | 情報が載っている欄の見出し（ページ・本の表記どおり） |
| `pages` | VARCHAR(32) NULL | 本のページ（「34」「34-35」。サイトでは「p.」を前に付ける） |
| `publisher` | VARCHAR(256) | Web のページは発行者（ページの著作権表記の名前どおり）。本は出版社 |
| `published_on` | DATE NULL | 本の発行日 |
| `url` | VARCHAR(1024) NULL | 開いたページの URL（見出しへの `#` 付きでもよい）。Web のページでは必須（CHECK 制約） |
| `checked_on` | DATE NULL | そのページで確かめた日。Web のページでは必須（CHECK 制約） |
| `notes` | TEXT NULL | 備考（内部用） |

サイトの人物・企業・キャラクターの詳細ページでは脚注の形で出す。本文の項目（読みの行・誕生日・没年・設立・解散。企業は「メンバー履歴」「所属スタッフのクレジット」の見出しも。キャラクターは基本情報の「よみ」「誕生日」と、プリキュア情報の「学校」「学年・組」「家業」）のすぐ後ろに上付きの番号 `[N]` を付け、ページの一番下（外部リンクの後）の「出典」に、番号ごとに小さい字で並べる。Web のページは「「ページタイトル」＞欄の見出し 発行者 URL（YYYY年M月D日確認）」、本は「『書名』＞欄の見出し 出版社（YYYY年M月D日発行） p.ページ」の形（欄の見出し・発行日・ページが無ければ、その部分を出さない）。同じ出典を根拠にする項目は同じ番号を指す。入力用のデスクトップアプリ（Catalog）では「クレジット系マスタ管理」の人物タブ・団体タブ・キャラクタータブの「出典…」から編集する（種類で「Web のページ」か「本」を選ぶと、使う欄が切り替わる）。

##### 代表作（プリキュアを除く）（person_notable_works）

人物がプリキュアシリーズの外で作品の顔になる役職を担当した作品を、1 行 = 1 人物 × 1 作品 × 1 役職で持つ。作品はプリキュアの外のものなので作品マスタにはつながず、作品名・役職をテキストで持つ。

| 列 | 型 | 説明 |
|---|---|---|
| `work_id` | INT PK AUTO_INCREMENT | 主キー |
| `person_id` | INT NOT NULL FK → `persons` | 人物（人物を消すと連動して消える） |
| `display_order` | SMALLINT UNSIGNED | 人物ごとの並び順（小さい順。同じなら `year_from` 順） |
| `work_title` | VARCHAR(256) | 作品名 |
| `role_label` | VARCHAR(64) | 役職。公式のスタッフ表の表記どおりに書く（入力画面に候補があり、候補以外も入れられる） |
| `year_from` / `year_to` | SMALLINT UNSIGNED NULL | 時期（年）。1 年だけなら `year_to` は NULL。`year_to` だけは持てず、`year_from` ≦ `year_to`（CHECK 制約） |
| `official_url` | VARCHAR(1024) NULL | 作品の公式サイト。サイトで作品名からリンクする先 |
| `official_url_is_archive` | TINYINT(1) | 1 なら `official_url` は閉鎖済み公式サイトのアーカイブ（Internet Archive） |
| `source_url` | VARCHAR(1024) NULL | 裏取りに使ったスタッフ表のページ（内部用。サイトには出さない） |
| `notes` | TEXT NULL | 備考 |

対象の役職は系統で決める。監督の系統（監督・総監督・シリーズ監督・シリーズディレクター・チーフディレクター）、キャラクターデザインの系統（キャラクターデザイン・キャラクター原案・キャラクターコンセプトデザイン）、シリーズ構成、プロデューサー。表記は「キャラクターデザイン」などに言い換えず、公式の表記のまま持つ。載せるのは 1 人 10 作まで。

載せるのは、作品の公式サイトのスタッフ表で確かめられたものだけにする。Wikipedia は候補を見つける手がかりにだけ使い、出典にもリンク先にもしない。公式サイトが閉鎖されていて、Internet Archive に残る公式サイトのスタッフ表で確かめたときは、アーカイブの URL を `official_url` に入れて `official_url_is_archive` を 1 にする。

人物詳細では「音楽クレジット」の後、「外部リンク」の前に「代表作（プリキュアを除く）」のセクションを置き、「年 ｜ 作品 ｜ 役職」の表で並び順どおりに出す（年は「2010」「2010–2012」）。作品名は公式サイトへの外部リンク（`target="_blank" rel="noopener nofollow"`）で、アーカイブへリンクする行はリンクの後ろに「公式サイトのアーカイブ」の札を添える。行の無い人物には出さない。入力は Catalog の「クレジット系マスタ管理」→ 人物タブ → 「代表作…」のダイアログで、選んだ人物の代表作を追加・更新・削除する（その場で DB に反映）。

##### 役職履歴（person_positions）

人物の会社での役職の移り変わりを、1 行 = 1 回の異動（その日付で就いた役職）で持つ。

| 列 | 型 | 説明 |
|---|---|---|
| `position_id` | INT PK AUTO_INCREMENT | 主キー |
| `person_id` | INT NOT NULL FK → `persons` | 人物（人物を消すと連動して消える） |
| `company_id` | INT NULL FK → `companies` | その役職の会社（会社を消すと NULL） |
| `display_order` | SMALLINT UNSIGNED | 人物ごとの並び順（小さい順。同じなら異動日順）。日付不明の行もこの順で置く |
| `effective_date` | DATE NULL | 異動日。NULL は日付不明 |
| `position_text` | VARCHAR(255) | 役職。発表の表記どおりに書く |
| `source_url` | VARCHAR(1024) NULL | 裏取りに使った発表のページ（内部用。サイトには出さない） |
| `notes` | TEXT NULL | 備考 |

人物詳細では「代表作（プリキュアを除く）」の後、「外部リンク」の前に、並び順で同じ会社が続く行ごとに「役職履歴（会社名）」の見出し（クレジットの役職と紛れないよう会社名を添え、企業詳細へリンクする）と「異動日 ｜ 役職」の表を出す。異動日は「平成27(2015)/06/01付」の形（元号の 1 年目は「元」、`WarekiDate`）、日付不明は「？」。行が無い人物には出さない。Catalog のクレジット系マスタ管理の人物タブの「役職履歴…」で編集する（ボタンを押した時点で DB に反映）。

DDL ファイル: [`db/schema.sql`](db/schema.sql)（新規構築用、全テーブル含む）
マイグレーション: [`db/migrations/`](db/migrations/) … バージョン別の差分 SQL 群。新規構築では不要。既存環境の更新時に順次適用。各スクリプトは冪等。収録対象はスキーマ変更とマスタ変更のみで、一回限りのデータ修正は含まない。

### ER 概要

```
series_kinds ──┐
               ├── series ──┬── episodes ──── episode_parts
series_relation_kinds ──┘    │            │
                              ├── (self-ref)  part_types
                              │
                              └── discs ── tracks ──┬── song_recordings ── songs
                                  ▲          │      │       │
                                  │          │      │       └── song_recording_bgm_assignments
                                  │          │      │                  │ (両性紐付け、パート別)
                                  │          │      └── bgm_cues ──────┘
                                  │          │         │ (M 番号)
                                  │          │         └── bgm_sessions ── bgm_sections
                                  │          │            (録音セッション)  (セッション内の区分)
                                  │          │
                                  │          └── video_chapters (BD/DVD チャプター)
                                  │
                              products
                              (販売単位メタ情報、series_id は持たない)

                              付随マスタ: product_kinds / disc_kinds / track_content_kinds /
                                           song_music_classes / song_size_variants / song_part_variants
```

> **シリーズの所在**: シリーズ所属は `products` ではなく `discs` 側の属性として持つ。1 商品内に複数シリーズのディスクが混在するケースや、1 シリーズに 1 ディスクだけが対応するケースの双方を自然に表現できる構造とするため。

---

### エピソード系テーブル

> **マスタ系テーブル共通の監査列**
>
> 以下 10 本のマスタ（`series_kinds` / `series_relation_kinds` / `part_types` / `product_kinds` / `disc_kinds` / `track_content_kinds` / `song_music_classes` / `song_size_variants` / `song_part_variants` / `bgm_sessions`）は、すべて次の 4 列を共通して持つ。Catalog GUI の「マスタ管理」タブからレコードを追加・更新した際の履歴を残すことが目的。
>
> | 列名 | 型 | 説明 |
> |---|---|---|
> | `created_at` | TIMESTAMP DEFAULT CURRENT_TIMESTAMP | レコード作成日時（DB が自動付与） |
> | `updated_at` | TIMESTAMP DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP | レコード最終更新日時（DB が自動付与） |
> | `created_by` | VARCHAR(64) NULL | レコード作成者（Catalog GUI は `Environment.UserName` を設定） |
> | `updated_by` | VARCHAR(64) NULL | レコード最終更新者（同上） |
>
> 下記の各マスタ定義表では監査列の記載を省略する（共通列として本節を参照）。Model 側では `CreatedBy` / `UpdatedBy` だけを公開し、`CreatedAt` / `UpdatedAt` は DB 任せ。

#### `series_kinds` — シリーズ種別マスタ

シリーズの分類コードを定義するマスタテーブル。

| 列名 | 型 | 説明 |
|---|---|---|
| `kind_code` | VARCHAR(32) PK | 種別コード（例: `TV`, `MOVIE`, `OVA`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) | 英語名 |
| `credit_attach_to` | ENUM('SERIES','EPISODE') | クレジット付与単位の宣言（既定 `EPISODE`） |

初期投入は 6 種：`TV`（TVシリーズ）/ `MOVIE`（秋映画）/ `MOVIE_SHORT`（秋映画 併映）/ `SPRING`（春映画）/ `SPIN-OFF`（スピンオフ）/ `EVENT`（イベント＝3D シアター上映等の特設枠）。`credit_attach_to` は `TV` / `SPIN-OFF` が `EPISODE`、映画系 3 種と `EVENT` が `SERIES`（`EVENT` はエピソード概念を持たずシリーズ単位でクレジットを保持）。サイトの種別欄と OGP カードの見出しは `name_ja` を出すが、`MOVIE_SHORT` のうち親との関係が `SEGMENT`（3 本立ての各作品）のものは、短編とは限らないので「秋映画(同時上映)」（`MOVIE` の `name_ja` に「(同時上映)」を添える）と出す（`SeriesGenerator.LookupKindLabel`）。

#### `series_relation_kinds` — シリーズ関係種別マスタ

親子シリーズ間の関係を定義するマスタテーブル。

| 列名 | 型 | 説明 |
|---|---|---|
| `relation_code` | VARCHAR(32) PK | 関係コード（例: `COFEATURE`, `SEGMENT`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) | 英語名 |

#### `series` — シリーズ

プリキュア各作品（TV シリーズ・劇場版等）の情報を管理する中核テーブル。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK AUTO_INCREMENT | シリーズ ID |
| `kind_code` | VARCHAR(32) FK | シリーズ種別（→ `series_kinds`） |
| `parent_series_id` | INT FK NULL | 親シリーズ ID（→ `series` 自己参照） |
| `relation_to_parent` | VARCHAR(32) FK NULL | 親との関係種別（→ `series_relation_kinds`） |
| `seq_in_parent` | TINYINT UNSIGNED NULL | 親内での並び順（COFEATURE / SEGMENT 時は必須、CHECK 制約あり） |
| `title` | VARCHAR(255) | 正式タイトル（日本語） |
| `title_kana` | VARCHAR(255) NULL | タイトル読み（ひらがな） |
| `title_short` | VARCHAR(128) NULL | 略称（例: 「キミプリ」）。SiteBuilder の生成出力では原則として本列を一切参照しない（Web 表示は `title` のみ）。DB マスタ上は引き続き保持し、Catalog 側の編集 UI（コンボの省スペース表示など）で使用する。**唯一の例外**：ホーム「今月のカレンダー」の日セル内チップ（エピソード＝シリーズ略称＋話数、映画＝シリーズ略称）に限り、1 マスの限られた幅に収めるため `title_short` を用いる（未設定時は `title` にフォールバック） |
| `title_short_kana` | VARCHAR(255) NULL | 略称読み |
| `title_en` | VARCHAR(255) NULL | 英語タイトル |
| `title_short_en` | VARCHAR(128) NULL | 英語略称 |
| `slug` | VARCHAR(128) UNIQUE | URL 用スラッグ（CHECK: `^[a-z0-9-]+$`） |
| `start_date` | DATE | 放送/公開開始日 |
| `start_date_precision` | ENUM(`DAY`,`MONTH`,`YEAR`) NOT NULL DEFAULT `DAY` | 開始日の確かさ。`DAY`＝日付まで確か。`MONTH`＝年月まで（日は仮）。`YEAR`＝年まで（月日は仮）。放送・公開の時期が年や年月までしか発表されていない作品は、`start_date` に仮の日付を入れてここで確かな範囲を選ぶ。サイトは `DAY` 以外の作品の期間を「2027年放送予定」「2027年7月公開予定」（EPISODE 系は放送、映画などは公開）と出し、構造化データの `startDate` を出さず、meta description も同じ書き方にする。今日は何の日（映画の公開日）には積まず、年だけの映画には「（春公開）」などの季節も付けない。エピソード管理アプリ（Episodes）の作品の編集画面で、開始日の横の 3 択から選ぶ |
| `end_date` | DATE NULL | 放送終了日（CHECK: `start_date ≤ end_date`） |
| `episodes` | SMALLINT UNSIGNED NULL | 話数 |
| `run_time_seconds` | SMALLINT UNSIGNED NULL | 1 話あたりの標準尺（秒） |
| `toei_anim_official_site_url` | VARCHAR(1024) NULL | 東映アニメーション公式サイト URL |
| `toei_anim_lineup_url` | VARCHAR(1024) NULL | 東映ラインナップ URL |
| `abc_official_site_url` | VARCHAR(1024) NULL | ABC（テレビ朝日系）公式サイト URL |
| `amazon_prime_distribution_url` | VARCHAR(1024) NULL | Amazon Prime Video 配信 URL |
| `film_rating_no` | VARCHAR(16) NULL | 映倫審査番号（映画のタイトルカードに併記。クレジットの役職 `TITLE` のテンプレで `{FILM_RATING_NO}` として出す） |
| `film_cj_mark` | TINYINT(1) NOT NULL DEFAULT 0 | タイトルカードに CJ マークが付くか（役職 `TITLE` のテンプレで `{CJ_MARK}` として出す。付く作品では「CJ」、付かない作品では空） |
| `vod_intro` | SMALLINT UNSIGNED NULL | 配信版の東映動画タイトル尺（秒） |
| `storyboard_display` | ENUM(`SEPARATE`,`MERGE`,`MERGE_SAME_PERSON`,`JOIN_SAME_PERSON`) NOT NULL DEFAULT `SEPARATE` | 絵コンテ（`STORYBOARD`）と演出（`EPISODE_DIRECTOR`）のクレジットの出し方（サイトのクレジットと Catalog のプレビューで効く。カード内で隣接する 2 役職が対象）。`SEPARATE`＝それぞれの役職名で出す（映画など）。`MERGE`＝いつも「演出」にまとめる。顔ぶれが同じなら「(絵コンテ・)演出」の下に名前を 1 回ずつ、違えば「演出」の欄に「A (絵コンテ)」「B (演出)」と並べる。一部だけ重なるなら 1 人 1 行にして、両方を担った人は「A (絵コンテ・演出)」と出す（TV の『ふたりはプリキュア』〜『ドキドキ！プリキュア』）。`MERGE_SAME_PERSON`＝顔ぶれが同じときだけ「(絵コンテ・)演出」の下に名前を 1 回ずつ出し、一部だけ重なる・重ならないならそれぞれの役職名で全員を出す（TV の『ハピネスチャージプリキュア！』以降。兼業の回は画面に「演出」だけが出て、分業の回は「絵コンテ」「演出」が別々の役職名で出る）。`JOIN_SAME_PERSON`＝顔ぶれが同じときだけ「絵コンテ・演出」の下に名前を 1 回ずつ出し、それ以外は `MERGE_SAME_PERSON` と同じ（オトナシリーズ。兼業の回は画面に「絵コンテ・演出」の見出しが出る）。顔ぶれが同じとは、両役職のエントリの人数が同じで、表示順に並べた各エントリの名義（名義が無ければ表記）が同じこと。エピソード管理アプリ（Episodes）の作品の編集画面で 4 択から選ぶ |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

**CHECK 制約:**
- `ck_parent_relation`: 親 ID・関係種別・順序は「全 NULL」か「親 ID + 関係種別が両方 NOT NULL」のいずれか
- `ck_seq_cofeature` / `ck_seq_segment`: COFEATURE / SEGMENT 関係時は seq_in_parent が 1 以上必須
- `ck_dates_order`: 終了日は開始日以降
- `ck_slug_format`: スラッグは小文字英数字とハイフンのみ

#### `series_key_staff_roles` — 作品ごとのメインスタッフの役職

シリーズ一覧のカードのバッジと、シリーズ詳細のメインスタッフ（OGP カードを含む）に出す役職・並び・色。行の無い作品にはメインスタッフを出さない。エピソード管理アプリ（Episodes）の「シリーズ編集」画面の「メインスタッフ」の欄で編集する。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK FK | 作品（→ `series`。作品を消すと行も消える） |
| `role_code` | VARCHAR PK FK | メインスタッフとして出す役職（→ `roles`） |
| `display_order` | TINYINT UNSIGNED NOT NULL | 作品の中の並び順（小さいほど先。画面で保存すると 1 から振り直す） |
| `badge_color` | CHAR(7) NOT NULL | バッジの色（`#rrggbb` の小文字。`ck_series_key_staff_roles_color`）。地・枠・字の色はこの色から作る |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

#### `series_related_links` — 作品ごとの関連記事（手で入れる行）

作品詳細の「関連記事」の節に出す記事（precure.news の記事〔感想記事を除く〕、その作品が主題のコラムなど）。コラムは `/articles/{slug}/` の形で入れる。出るのは `is_enabled` が 1 の行だけで、並び順の順に並ぶ。行は SQL で入れる。

| 列名 | 型 | 説明 |
|---|---|---|
| `link_id` | INT PK AUTO_INCREMENT | 行の ID |
| `series_id` | INT NOT NULL FK | 作品（→ `series`。作品を消すと行も消える）。`url` との組で一意 |
| `title` | VARCHAR(255) NOT NULL | 記事の題（表示どおり） |
| `url` | VARCHAR(512) NOT NULL | 記事の URL |
| `site_label` | VARCHAR(64) NOT NULL | サイトの名前（precure.news など。題の脇に小さく出す） |
| `published_on` | DATE NULL | 記事の日付（無ければ出さない） |
| `display_order` | SMALLINT UNSIGNED NOT NULL | 並び順（小さいほど先） |
| `is_enabled` | TINYINT(1) NOT NULL DEFAULT 1 | 0 にすると出さない |

#### `series_shop_items` — 作品ごとの販売中の商品（手で入れる行）

作品詳細・各話の詳細・トップページの「販売中の商品」の枠の候補のうち、手で入れる行。商品の表に無い Blu-ray や、別の作品のページにも出したい商品に使う（作品に結び付く音楽商品は自動で候補になるので、ここには入れない）。候補になるのは `is_enabled` が 1 で `is_buyable` が 1 の行だけ。行は SQL で入れる。`is_buyable`・`availability_type`・`image_url`・`checked_at` は AmazonSync の `--shop-check` が書き戻す。

| 列名 | 型 | 説明 |
|---|---|---|
| `shop_item_id` | INT PK AUTO_INCREMENT | 行の ID |
| `series_id` | INT NOT NULL FK | 作品（→ `series`。作品を消すと行も消える）。`asin` との組で一意 |
| `asin` | VARCHAR(16) NOT NULL | Amazon の ASIN |
| `title` | VARCHAR(255) NOT NULL | 枠に出す商品名 |
| `media_label` | VARCHAR(32) NOT NULL | 媒体の札（Blu-ray・CD など） |
| `product_catalog_no` | VARCHAR(32) NULL FK | 音楽商品なら、その商品（→ `products`）。枠に商品詳細へのリンクを付ける |
| `release_date` | DATE NULL | 発売日（予約受付中の行に添える） |
| `display_order` | SMALLINT UNSIGNED NOT NULL | 並び順（小さいほど先） |
| `is_enabled` | TINYINT(1) NOT NULL | 0 にすると、売られていても出さない |
| `is_buyable` | TINYINT(1) NULL | 売られているか（1＝出す・0＝出さない・NULL＝まだ確かめていない） |
| `availability_type` | VARCHAR(32) NULL | Amazon が返した在庫の種別（`IN_STOCK`・`PREORDER` など） |
| `image_url` | VARCHAR(512) NULL | 商品画像の URL（Amazon のもの。確かめるたびに取り直す） |
| `checked_at` | DATETIME NULL | 最後に確かめた時刻 |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

#### `product_shop_states` — 音楽商品が Amazon で売られているかの状態

「販売中の商品」の枠の候補になる音楽商品（作品に結び付く盤を持ち、CD の ASIN がある商品）の販売の状態。AmazonSync の `--shop-check` が書く。候補になるのは `is_buyable` が 1 の商品だけ。商品の表（`products`）には書かない（点検のたびに商品の更新日時が動かないようにするため）。

| 列名 | 型 | 説明 |
|---|---|---|
| `product_catalog_no` | VARCHAR(32) PK FK | 商品（→ `products`。商品を消すと行も消える） |
| `is_buyable` | TINYINT(1) NOT NULL | 売られているか（1＝候補にする・0＝しない） |
| `availability_type` | VARCHAR(32) NULL | Amazon が返した在庫の種別（`IN_STOCK`・`IN_STOCK_SCARCE`・`PREORDER` など） |
| `image_url` | VARCHAR(512) NULL | 枠に出す画像の URL（Amazon の小さい画像 medium、160px。枠は 52px で出すため）。空なら枠は商品の代表の画像を出す |
| `checked_at` | DATETIME NOT NULL | 最後に確かめた時刻 |

#### `series_episode_staff_roles` — 作品ごとの各話のスタッフの札の役職

作品のページのエピソード一覧・トップページの「今後の放送予定」「最新エピソード」・`/episodes/`・エピソード詳細のスタッフ欄（OGP カードを含む）に出す、各話のスタッフの札の役職・並び・色。行の無い作品には札を出さない。エピソード管理アプリ（Episodes）の「シリーズ編集」画面の「エピソードの札」の欄で編集する。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK FK | 作品（→ `series`。作品を消すと行も消える） |
| `role_code` | VARCHAR PK FK | 各話の札に出す役職（→ `roles`） |
| `display_order` | TINYINT UNSIGNED NOT NULL | 作品の中の並び順（小さいほど先。画面で保存すると 1 から振り直す） |
| `badge_color` | CHAR(7) NOT NULL | 札の色（`#rrggbb` の小文字。`ck_series_episode_staff_roles_color`）。地・枠・字の色はこの色から作る |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

#### `episodes` — エピソード

各話の情報を管理するテーブル。複数のナンバリング体系を持つ。

| 列名 | 型 | 説明 |
|---|---|---|
| `episode_id` | INT PK AUTO_INCREMENT | エピソード ID |
| `series_id` | INT FK | 所属シリーズ（→ `series`） |
| `series_ep_no` | INT | シリーズ内話数（1始まり） |
| `total_ep_no` | INT UNIQUE NULL | プリキュアシリーズ通算話数 |
| `total_oa_no` | INT UNIQUE NULL | プリキュアシリーズ通算放送回数 |
| `nitiasa_oa_no` | INT UNIQUE NULL | ニチアサ枠通算放送回数 |
| `title_text` | VARCHAR(255) NULL | サブタイトル（プレーンテキスト）。NULL = 未確定（放送予定だけ確定している状態）。NULL を許すのは `magazine_subtitle_status` が非公開 / 未定のときのみ |
| `title_rich_html` | TEXT NULL | サブタイトル（ルビ付き HTML） |
| `title_kana` | VARCHAR(255) NULL | サブタイトル読み（ひらがな） |
| `title_char_stats` | JSON NULL | サブタイトルの文字統計 JSON |
| `on_air_at` | DATETIME | 放送日時（JST 想定） |
| `on_air_date` | DATE GENERATED | `on_air_at` から算出される放送日（STORED） |
| `toei_anim_summary_url` | VARCHAR(1024) NULL | 東映あらすじページ URL |
| `toei_anim_lineup_url` | VARCHAR(1024) NULL | 東映ラインナップ URL |
| `youtube_trailer_url` | VARCHAR(1024) NULL | YouTube 予告動画 URL（次回予告） |
| `youtube_special_trailer_url` | VARCHAR(1024) NULL | 特別予告（本放送時）の YouTube 動画 URL |
| `magazine_subtitle_status` | ENUM NULL | アニメ雑誌でのサブタイトル掲載状態（`PUBLISHED`=掲載 / `NOT_DISCLOSED`=非公開 / `UNDECIDED`=未定 / `NOT_LISTED`=掲載なし）。NULL = データなし（未調査、サイト非表示）。`NOT_LISTED` は「誌面を確認した結果その号に当該作品の枠自体が無かった」ことを表し、未調査の NULL とは区別する。どの号に載る（載らなかった）かは `magazine_issues` と放送日から導出する |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

**CHECK 制約:**
- `ck_nitiasa_matches`: `nitiasa_oa_no = total_oa_no + 978`
- `ck_series_ep_no_pos` / `ck_total_ep_no_pos` / `ck_total_oa_no_pos` / `ck_nitiasa_oa_no_pos`: 各話数は 1 以上
- `ck_ep_title_or_magazine_reason`: サブタイトル未確定（`title_text` NULL）を許すのは `magazine_subtitle_status` が `NOT_DISCLOSED` / `UNDECIDED` / `NOT_LISTED` のときのみ（掲載・データなしでサブタイトル無しはエラー）

#### `magazine_issues` — アニメ雑誌の号マスタ

アニメ雑誌の「号」を管理するマスタテーブル。各誌の発売日はほぼ横並びのため誌名は持たず、実際の発売日 1 つを代表値として持つ。ある号がサブタイトルを掲載する対象は「その号の掲載開始日から 1 か月間」に放送されるエピソードで、エピソード → 号の対応は放送日から `MagazineIssueResolver` が導出する（エピソード側には号情報を持たせない）。

掲載範囲は **号の前月 10 日 〜 当月 10 日の前日**でちょうど 1 か月ぶんあり、`MagazineIssue.CoverageStartDate` / `CoverageEndDateExclusive` が (`issue_year`, `issue_month`) から導出する（専用の列は持たない）。範囲が号単体で閉じているため**号マスタは連続している必要も次号を先行登録する必要もなく**、必要な号だけを飛び飛びに登録してよい（未登録の月に放送された回は前後の号へ吸い寄せられず、担当号未確定として扱われる）。アニメ誌は毎月 10 日発売が原則だが、10 日が土日にあたる号は発売日そのものが繰り上がる。このとき**掲載範囲の境界は 10 日から動かない**ため、`release_date` を範囲判定に使ってはならない（2026 年 2 月号〜9 月号の 8 号で検証済み。例：9 月号は 8/7 発売だが 8/9 放送回は 8 月号側にあり、掲載は 8/16 から始まる）。`release_date` は「2026年8月7日発売」という表示専用。

| 列名 | 型 | 説明 |
|---|---|---|
| `issue_year` | SMALLINT UNSIGNED PK | 号の年（「2026年9月号」の 2026） |
| `issue_month` | TINYINT UNSIGNED PK | 号の月（「2026年9月号」の 9。CHECK で 1〜12） |
| `release_date` | DATE UNIQUE | 実際の発売日（各誌横並びの代表日）。表示専用で、掲載範囲の判定には使わない |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |

**複合 PK**: `(issue_year, issue_month)`

#### `fonts` — 作品で使われた書体のマスタ

1 行 = 放送で使われた書体 1 つ（「ファン蘭 B」のように書体名＋ウェイト）。フォントのページ（`/fonts/`・`/fonts/{書体}/`）・書体の見本・サブタイトルのテロップ画像・免責事項（`/disclaimer/`）の使用フォントの一覧は、書体の情報をすべてこの表から引く。見本とテロップ画像は `render_font_name`（手元の書体）で描き、放送の書体が手元に無いときは別のウェイトや改刻版で描ける（`render_family_name`・`render_weight` が放送の書体と違えば、サイトに「見本は ○○ で代用（放送は △△）」と出す。改刻版のように代用でない描き方は `render_note` の文を見本に添える）。手元に無い書体は `render_font_name` を NULL にして見本を描かない。値は SQL で入れる（Catalog に編集画面は無い）。

| 列名 | 型 | 説明 |
|---|---|---|
| `font_id` | INT PK AUTO_INCREMENT | 書体 ID |
| `foundry` | VARCHAR(16) | 書体の作り手。`SHAKEN`（写研）/ `MORISAWA`（モリサワ）/ `FONTWORKS`（フォントワークス） |
| `family_name` | VARCHAR(64) | 書体名（提供元の書き方。「ファン蘭」「UD丸ゴ_ラージ」） |
| `weight` | VARCHAR(16) NULL | ウェイト（「B」「DB」）。ウェイトの無い書体・ウェイトの分からない書体は NULL |
| `render_font_name` | VARCHAR(64) NULL | 見本・テロップ画像を描く手元の書体（Windows の書体名。「A-SK ファン蘭 Min2 E」） |
| `render_family_name` | VARCHAR(64) NULL | 見本を描く書体の名前（「石井ゴシック」）。NULL なら `family_name` と同じ |
| `render_weight` | VARCHAR(16) NULL | 描く書体のウェイト。書体名かウェイトが放送の書体と違えば代用 |
| `render_note` | VARCHAR(128) NULL | 見本に添える注記の述部（「改刻版の石井ゴシック B で描いています」）。主語はサイトが付ける（一覧は「組見本は」、書体のページは「書体見本と組見本は」）。NULL なら、代用のときだけ「組見本は「○○」で代用（作品中では「△△」）」を自動で出す |
| `license_kind` | VARCHAR(16) NULL | 描く書体のライセンス。`FONTWORKS_LETS`（フォントワークス LETS）/ `MORISAWA_FONTS`（Morisawa Fonts。写研の A-SK 書体もこちら） |
| `product_url` | VARCHAR(1024) NULL | 提供元の製品ページ（モリサワ・フォントワークス） |
| `archive_url` | VARCHAR(1024) NULL | 写研アーカイブの書体のページ |
| `notes` | TEXT NULL | 内部メモ（サイトに出さない） |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |

**UNIQUE**: `(foundry, family_name, weight)`

#### `series_font_usages` — 作品のどこにどの書体を使ったか

1 行 = 作品 × 使う場所 × 時期（× 本放送だけの範囲）。使う場所（`usage_kind`）は `OP_CREDIT`（OP クレジット）/ `OP_LYRICS`（OP 歌詞）/ `OP_LYRICS_RUBY`（OP 歌詞のルビ）/ `SUBTITLE`（サブタイトル）/ `SUBTITLE_RUBY`（サブタイトルのルビ）/ `ED_CREDIT`（ED クレジット）/ `ED_LYRICS`（ED 歌詞）/ `ED_LYRICS_RUBY`（ED 歌詞のルビ）。ルビの書体が親字と同じ作品でも、ルビの大きさを持つために行を作る。サブタイトルのテロップ画像の書体も、ここのサブタイトル・サブタイトルのルビの通常の行から引く（`SeriesRepository` が `Series.FontSubtitle` / `FontSubtitleRuby` に入れる。ルビが親字と同じ書体なら NULL）。本放送だけ書体の違う回は `is_broadcast_only` の行を足す（通常と同じ書体なら行を足さない）。値は SQL で入れる。

| 列名 | 型 | 説明 |
|---|---|---|
| `usage_id` | INT PK AUTO_INCREMENT | 行 ID（見本の画像のファイル名 `font-samples/{シリーズslug}/{usage_id}.png` にも使う） |
| `series_id` | INT FK → `series` | 作品 |
| `usage_kind` | VARCHAR(24) | 使う場所（上記の 8 つ） |
| `period_no` | TINYINT UNSIGNED DEFAULT 1 | 時期（1 = 前期・通期、2 = 後期 …）。同じ場所に通常の時期が 2 つ以上ある作品は「（前期）」「（後期）」を添えて出す |
| `variant_no` / `variant_label` | TINYINT UNSIGNED DEFAULT 1 / VARCHAR(32) NULL | 色違い。同じ場所・時期で装飾の色だけが違う行を番号で分け、呼び名（「ピンク」「水色」）を使う場所の名前に添えて出す |
| `is_broadcast_only` | TINYINT(1) DEFAULT 0 | 本放送だけの書体なら 1（「（本放送の第 N〜M 話）」を添えて出す） |
| `first_episode_no` / `last_episode_no` | SMALLINT UNSIGNED NULL | 使った話の範囲（NULL は時期の全話） |
| `font_id` | INT FK → `fonts` | 書体 |
| `is_weight_unknown` | TINYINT(1) DEFAULT 0 | ウェイトが決めきれていなければ 1（「（ウェイト不明）」と出す） |
| `modification_note` | VARCHAR(64) NULL | 書体に手を加えた旨（「太め加工」など。サイトに出す） |
| `size_px` | DECIMAL(5,1) NULL | 字の大きさ。画面の高さを 1080 としたときの px で、字の見た目の高さではなく仮想ボディ（em）。SD の画面は 1080 に合わせて換算する。クレジットは人名 |
| `ruby_raise_em` | DECIMAL(4,3) NULL | ルビのベースラインの、親字のベースラインからの高さ（親字の大きさに対する比）。ルビの行で持つ |
| `ruby_letter_spacing_em` | DECIMAL(4,3) NULL | ルビの字と字の間に足す空き（ルビの大きさに対する比） |
| `ruby_grouping` | VARCHAR(8) NULL | ルビの置き方。`MONO`（1 字ずつ親字の上）/ `JUKUGO`（熟語全体の上にひと続き）/ `SPREAD`（熟語の幅に均等）。歌詞の見本はルビの行の大きさ・高さ・字間・置き方で組む |
| `oblique_deg` | DECIMAL(3,1) NULL | 斜体の角度（度、右に倒す。NULL は 0）。書体の見本もこの角度で傾けて描く（`SubtitleTelopProfile.BaseObliqueDegrees`） |
| `role_size_px` | DECIMAL(5,1) NULL | クレジットの役職名の大きさ（同上） |
| `layout` | JSON NULL | 組み方。形は `{"version": 1, "provisional": false, "screen": {...}, "roles": {...}, "name": {...}, "cast": {...}, "space": 0.96}` で、`screen` は画面の中の位置（`x`・`y` は画面の幅・高さに対する比。クレジットは人名の 1 行目の左端・ベースライン、歌詞とサブタイトルは行（サブタイトルは 1 行目）の中心・ベースライン。`aspect` は `16:9`〔既定〕か `4:3`）、`roles` は役職名ごと（「原作」「原画」。同じ時期でも役職名で組みが違うことがあるので役職名を鍵にする）の `span`（役職名の字の大きさを 1 とした字取り）・`position`（`left` 人名の 1 行目の左 / `above` 人名の上）・`dx`（役職名の左端から人名の左端までの横の差）・`baselineOffset`（役職名のベースラインの、人名のベースラインからの高さ。上を正）・`maxWidth`（役職名の幅の上限。人名の字の大きさに対する比で、超える役職名はこの幅まで長体で詰める。役職名の欄の幅が決まっている組み用）、`name` は人名の `span`（字取り。OP の 1 行だけの人名も字間を空けて組む年は持つ）・`pitch`（行送り）・`condense`（字取りに収まらない名前を長体で詰めるか）・`columns`（列の数。2 列以上は行ごとに左の列から右の列へ並べ、右端まで埋めたら次の行の左へ移る）・`columnPitch`（列の左端どうしの間隔）・`columnSpans`（列ごとの字取り。左の列から順で、放送で列によって字取りが違うときに持つ。足りない列は `span`）・`solid`（ベタ組みにするか。既定 true。false なら書体の詰め情報で詰めてから字取りの幅に割り付ける）・`blockGap`（役職名のまとまりが縦に続くとき、前のまとまりの最後の行から次のまとまりの 1 行目までを行送りにこの空きを足した長さにする。既定 0）、`cast` は声の出演の `headingSize`・`headingGap`・`charSize`・`charAlign`（役名のそろえ `left` / `right`）・`charSpan`・`columnGap`・`pitch`・`nameSpan`、`space` は歌詞の全角の空白の空き（半角の空白だけのまとまりは、書体の半角の空白の字送りに前後の字間 2 つ分を足した空き）、`solid` は歌詞をベタ組み（書体の詰め情報を使わない。kern・palt とも切る）で組むか、`letterSpacing` は歌詞の字と字のあいだに足す空き（歌詞の字の大きさに対する比）、`punctHalf` はベタ組みの歌詞で全角の約物（括弧・「！」「？」・句読点など）だけを palt で半分の幅に詰めるか（約物半角）、`latinSpacing` は欧文（英数字・半角の記号）と約物のあとに `letterSpacing` に加えて足す空き（行の最後の字のあとには足さず、欧文・約物のすぐあとの空白のあとにも足す）、`smallKana` はベタ組みの歌詞で小書きの仮名（「っ」「ゃ」など）にかける palt の割合（0〜1）、`subtitle` はサブタイトルの `rubyKeepWidth`（true なら親字の行に長体をかけても振り仮名は細くしない）・`episodeLineScales`（回ごとの行の横の倍率。シリーズ内話数 → 行の順の倍率で、作品の組み方で決まった長体の率にさらに掛ける。放送が回ごとに手で長体の率を決めている作品用で、各話のテロップ画像だけに効く）・`episodeLineOffsets`（回ごとの行の位置のずれ。シリーズ内話数 → 行の順の [横, 縦] で、親字の大きさに対する比、右・下を正。各話のテロップ画像だけに効く）・`episodeRubyOffsets`（回ごとの行の振り仮名の高さのずれ。シリーズ内話数 → 行の順のずれで、親字の大きさに対する比、上を正。作品の振り仮名の高さに足す。各話のテロップ画像だけに効く）・`anchor`・`maxWidth`（行の最大幅。画面の幅に対する比で、本編のいちばん長い行の幅。フォントのページの見本と各話のテロップ画像は、これを超える行をその幅まで長体で詰める）・`condenseMin`（長体の下限の目安。各話のテロップ画像は字の大きさを変えずに長体だけで収めるので、描き方には使わない）。値は人名（歌詞は歌詞）の字の大きさに対する比で、測っていない項目は省く。ほかのカードや年の値から作った暫定の値には `provisional: true` を付ける。場面の見本はこの値で置く。読み書きは `TelopLayout` |
| `decoration` | JSON NULL | 装飾（字の色・フチ・影・光彩）。書体の見本をこの体裁で描き、NULL ならテロップの既定の体裁（白い字・黒い丸フチ・右下の黒い影）にする。形は `{"version": 1, "fill": "#FFFFFF", "join": "ROUND", "layers": [...]}` で、`fill` は字の塗りの色、`join` はフチの角の形（`ROUND` / `MITER`）、`layers` は字の下に下から順に重ねる層。層は `kind` が `outline`（フチ。`width` 字の輪郭からの太さ・`blur` ぼかし）か `shadow`（影。`dx` / `dy` ずれ〔右・下を正〕・`blur` ぼかし・`spread` 影の形の太さ〔省略ならいちばん太いフチの外形〕・`spreadX` 左右だけ余分に広げる幅〔横に長い影・帯〕・`ring` 影の形を外周の輪だけにする幅〔半透明の帯の外周に暗い縁を引く〕）で、どちらも `color`（`#RRGGBB`）と `opacity`（0〜1）を持つ。値はすべて字の大きさに対する比、ぼかしはガウスぼかしの標準偏差。2 重フチは太いフチを下・細いフチを上に重ね、光彩はずれ 0 でぼかした影で表す。層には `bevel`（面取り。`highlight` / `shade` 明暗の色・`width` 幅・`angle` 光の向き〔度、0 が右・90 が下〕・`strength` 強さ・`overFill` 字の上に重ねるか・`shadeOpacity` 暗い側だけの濃さ〔0 なら光沢だけ〕・`noise` 面のでこぼこの強さ・`noiseScale` でこぼこの細かさ〔決まった種の乱れをぼかして山に足す〕・`chamfer` 断面を台形にする〔縁から `width` まで一定の傾きで上がり、内側は平ら。斜面は輪郭に沿った帯〕・`shadeFromFill` 暗い側を下の塗りの色をこの割合だけ暗くした色にする〔字の上の面取りだけ。塗りのグラデーションに沿う〕・`additive` 明るい側を色を混ぜずに光として足す〔字の上の面取りだけ。右下から青い光を当てるなど〕）もあり、フチは `innerColor`（字の輪郭側の色。フチの外の縁の `color` へ色を移す）、どの層も `gradient`（`axis` が `v` 縦／`h` 横、`colors`、`positions`、横のときの `tilt` 色の境目の傾き〔度、正なら上側が右へ倒れる〕、`period` 繰り返しの長さ〔字の大きさに対する比。0 なら行の字の範囲いっぱいに 1 度だけ〕、`angle` 色を移す軸の向き〔度、0 が右・90 が下。あれば字のある範囲の左上の角からこの向きへの射影で `period` ごとに繰り返し、行・字をまたぐ斜めの縞のグラデーションになる〕、`mirror` 繰り返しを行って戻る形にするか、`offset` 繰り返しの始まりのずらし、`perLine` 行ごとに移すか〔縦なら行ごとに親字の上端から下端まで、横（繰り返しなし）なら行ごとに親字の左端から右端まで〕、`lineColors` 行ごとの色の組〔1 行目から順の色の並び。行の数より少なければ繰り返し、色の位置は `positions` を共通に使う〕）を持てる。面取りの層は `spread` があれば字をその幅だけ太らせた形（内側のフチ）にだけかかる。ほかに省略できる部品として、`fillGradient`（塗りのグラデーション。`sceneLine`〔x0, y0, x1, y1、画面の幅・高さに対する比〕があれば、クレジットのまとまり全体に画面の座標で 1 つのグラデーションをかける。フォントのページの場面の画像だけに効く。`radial` が true なら、字のまとまりの中心から外へ同心円で色を移す環状のグラデーションで、`colors` の最初の色が中心、最後の色が外。まとまりは各話のサブタイトルの画像ならその画像の字の範囲、フォントのページの場面の画像ならクレジットの役職名と人名の全体〔行ごとの仮想ボディを合わせた四角〕で、中心からいちばん遠い角までの距離に `radius`〔既定 1〕を掛けた長さで外の色になり、その外は外の色のまま）・`fillChars`（字ごとの塗りの色。字の順に繰り返す）・`fillGrow`（塗りを太らせる幅。負の値なら塗りを内側へ細らせ、フチを字の輪郭の内側まで見せる）・`blur`（テロップ全体のやわらかさ。層と塗りを重ね終えた色と濃さをまとめてガウスぼかしでぼかす。放送の字の縁のわずかなぼけの分）・`innerGlow`（字の内側の光。`color`・`blur`）・`stripes`（塗りの上の斜線。`color`・`angle`・`period`・`width`・`offset`・`cross`〔true なら直交する向きにも引いて格子にする〕・`bands`〔線の下に敷く半透明の帯。`color`・`opacity`・`period`・`width`・`offset`。線と同じ向き（格子なら両方）に並べ、重なる所はさらに濃くなるチェック模様〕）・`sparkles`（塗りの上に散らすキラキラ。4 つの角の星を決まった間隔の格子に決まった種でずらして置く。`color`・`opacity`・`size` 高さ・`aspect` 幅と高さの比・`angle` 傾き〔負なら左へ倒れる〕・`period` 間隔・`jitter` ずらし・`sizeJitter` 大きさのばらつき・`verticalRange` 星を置く縦の範囲〔行の親字の上端 0〜下端 1 の from・to〕・`density` 格子の点に星を置く割合・`aspectJitter` 星ごとの幅のばらつき・`angleJitter` 星ごとの傾きのばらつき〔度〕）・`mottle`（塗りに混ぜるまだら模様。決まった種の乱れを格子の点に置いてなめらかにつないだ濃淡〔粗い粒と半分の細かい粒〕で `color` を混ぜる。`opacity` いちばん濃い所の割合・`scale` 粗い粒の大きさ・`contrast` 濃淡のコントラスト）・`ruby`（振り仮名だけの装飾。形は装飾と同じで、あれば振り仮名はこの装飾で描く。親字と振り仮名を別々に重ねたあと、両方の本体〔塗りと塗りの上の面取り〕をもう一度上に貼り、どちらのフチ・影も相手の字の本体にかぶらない）・`rubyFill`（振り仮名だけの塗りの色）・`roleFill`（クレジットの役職名だけの塗りの色）・`roleFillChars`（役職名だけの字ごとの塗りの色）・`charTilt`（決まった字だけを傾ける指定。`chars` 傾ける字・`angle` 角度〔度、上が右へ倒れるのを正。「！」「？」のまとまりの字〕・`loneAngle` 単独の字の角度〔無ければ `angle`〕・`questionRunAngle` 「？」が混ざるまとまりの字の角度〔無ければ `angle`。記号を別に置かない作品でも、すぐ隣の字が「！」「？」ならまとまりとみなし、まとまりの中の「？」自体は単独のときの角度のまま〕・`episodes` 傾ける回〔シリーズ内話数の配列。あれば載っていない回の各話のテロップ画像は傾けず、見本は傾ける〕・`dx` / `dy` ずれ。字ごとにベースラインの中央を軸に回す。サブタイトルの見本と各話のテロップ画像だけに効き、OGP カードには使わない）・`punctRunAdvance`（「！」「？」のまとまり〔2 字以上の連なりと行末の単独の字〕の字送り）・`punctFirstCenter`（前の字の送りの端からまとまりの最初の字の中心までの距離）・`punctLoneCenter`（単独の記号のときの同じ距離。無ければ `punctFirstCenter`。どちらも字の大きさに対する比で、サブタイトルの見本と各話のテロップ画像だけに効く）・`punctMidLone`（true なら行の途中の単独の「！」「？」も行末と同じ詰め方で置く。false なら行の途中のものは全角の幅を取る）・`glow`（字とフチをまとめてぼかした光彩。`color`・`width`・`blur`・`opacity`・`behindFill`〔true ならフチの上・字の下、false なら字の上も含めていちばん上〕）を持つ。クレジットの値は人名の字の大きさに対する比で、役職名も同じ太さで描く。装飾のある行の見本は、放送の画面と比べて体裁を測ったときと同じ計算（字の形を太らせる・ぼかす・ずらす・色を重ねる）で画素から描く（`TelopRaster`。字の形と装飾は出力の 2 倍の大きさの面で重ねてから平均して縮めるので、斜線・帯・キラキラの境目や太らせた縁がぎざぎざにならない。太らせ・細らせの距離は、字の形を出力の 4 倍の細かさでも塗った面で測って平均で戻すので、1 画素未満の太さもその値のまま効く）。読み書きは `TelopDecoration`（`version` で形の版を見分ける） |
| `display_note` | VARCHAR(255) NULL | サイトに添える注記 |
| `notes` | TEXT NULL | 内部メモ（サイトに出さない） |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |

#### `part_types` — パート種別マスタ

エピソードを構成するパートの種別を定義するマスタテーブル。

| 列名 | 型 | 説明 |
|---|---|---|
| `part_type` | VARCHAR(32) PK | パート種別コード（例: `AVANT`, `PART_A`, `PART_B`, `ED`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序。エディタのドロップダウンと統計ページのパート別集計表の並びに使う（エピソードページのパート描画順は `episode_parts.episode_seq` 依存で本列に依らない） |
| `default_credit_kind` | VARCHAR(16) NULL FK | 既定のクレジット区分（→ `credit_kinds`。`OPENING`=OP / `ENDING`=ED、他は NULL） |
| `singleton_per_episode` | TINYINT(1) | 同一エピソード内に 1 回までしか出現しない種別かを宣言する。既定 1。映画予告・各種告知・特別予告のみ 0 |

#### `episode_parts` — エピソードパート

エピソードの内部構成（アバン・OP・Aパート・Bパート・ED・次回予告等）とその尺を管理する。

| 列名 | 型 | 説明 |
|---|---|---|
| `episode_id` | INT PK FK | エピソード ID（→ `episodes`、CASCADE DELETE） |
| `episode_seq` | TINYINT UNSIGNED PK | パート順序（1始まり） |
| `part_type` | VARCHAR(32) FK | パート種別（→ `part_types`） |
| `oa_length` | SMALLINT UNSIGNED NULL | 本放送尺（秒） |
| `disc_length` | SMALLINT UNSIGNED NULL | 円盤（BD/DVD）尺（秒） |
| `vod_length` | SMALLINT UNSIGNED NULL | 配信尺（秒） |
| `supplement` | VARCHAR(255) NULL | 補足事項。パートの中身の添え書き（「OA時提供サイドスーパー」・コーナー名など）。サイトのフォーマット表の「補足事項」の列と、統計「フォーマットの違い」の添え書きに出す。Episodes エディタのパートの表の「補足事項」の列で編集する |
| `notes` | VARCHAR(255) NULL | 備考（サイトには出さない）。放送の記録の道具が書く「【本放送未確認】」の印を置き、サイトはこの印のある話のフォーマット表に「（本放送フォーマットは現在調査中です）」の赤字の断りを出す |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

**複合 PK**: `(episode_id, episode_seq)`

同一エピソード内の同一パート種別の重複は DB 制約ではなくマスタ側の宣言で制御する。`part_types.singleton_per_episode = 1` の種別は 1 話につき 1 回までで、`EpisodesEditorForm` の保存時検証が弾く。映画予告・各種告知・特別予告（`singleton_per_episode = 0`）は 1 話に複数行を持てる。

---

### 音楽・映像カタログ系テーブル

#### `episode_part_videos` — パートに結び付けた YouTube の動画

各話のパート（`episode_parts` の行）に、公式チャンネルの YouTube の動画を結び付ける。エピソード詳細のコーナーの動画に使う。

| 列名 | 型 | 説明 |
|---|---|---|
| `episode_id` / `episode_seq` | INT / TINYINT UNSIGNED PK FK | 動画を結ぶパート（→ `episode_parts`。パートを消すと行も消え、番号を振り直すと追従する） |
| `video_seq` | TINYINT UNSIGNED PK | パートの中の動画の順（1＝本放送のもの、2 からは別の ver.。`ck_episode_part_videos_seq`） |
| `video_id` | VARCHAR(16) UNIQUE | YouTube の動画 ID（同じ動画を 2 つのパートに結ばない） |
| `channel` | ENUM | 投稿したチャンネル（`PETITCURE` / `PRECURE_OFFICIAL` / `TOEI_ANIMATION`。`petitcure_videos` と同じ） |
| `title_text` | VARCHAR(255) NOT NULL | YouTube の題（そのまま） |
| `heading_text` | VARCHAR(255) NULL | 見出し（空ならパートの添え書き）。本放送ではコーナーが告知に差し替わった回の動画を、その告知のパートに結ぶときにコーナーの名前を入れる |
| `note_text` | VARCHAR(255) NULL | 動画の下に添える 1 行（「本放送では『プリキュアからのおねがい』が流れました」など。空なら添えない） |
| `published_at` | DATETIME NULL | 公開の時刻（日本時間） |
| `duration_seconds` | INT UNSIGNED NULL | 長さ（秒） |
| `notes` | TEXT NULL | 備考 |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |
| `is_deleted` | TINYINT | 論理削除 |

#### `product_kinds` — 商品種別マスタ

販売単位としての商品分類。

| 列名 | 型 | 説明 |
|---|---|---|
| `kind_code` | VARCHAR(32) PK | 種別コード（例: `DRAMA`, `CHARA_ALBUM`, `OST`, `THEME_SINGLE`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**:

| kind_code | name_ja | 細分条件 |
|---|---|---|
| `DRAMA` | ドラマ | — |
| `CHARA_ALBUM` | キャラクターアルバム | — |
| `CHARA_SINGLE` | キャラクターシングル | — |
| `LIVE_ALBUM` | ライブアルバム | — |
| `LIVE_NOVELTY` | ライブ特典スペシャルCD | — |
| `THEME_SINGLE` | 主題歌シングル | 下記以外 |
| `THEME_SINGLE_LATE` | 後期主題歌シングル | 所属シリーズ `kind_code='TV'` かつ 発売日 ≥ 放送開始年の 6/1 |
| `OST` | オリジナル・サウンドトラック | 下記以外 |
| `OST_MOVIE` | 映画オリジナル・サウンドトラック | 所属シリーズ `kind_code ∈ {MOVIE, SPRING}` |
| `RADIO` | ラジオ | — |
| `TIE_UP` | タイアップアーティスト | — |
| `VOCAL_ALBUM` | ボーカルアルバム | — |
| `VOCAL_BEST` | ボーカルベスト | — |
| `OTHER` | その他 | — |

※ 細分条件の判定は過去のデータ一括投入時にのみ適用された。Catalog GUI 上で手動編集する場合は任意のコードを選択可能。細分判定で参照される「所属シリーズ」は、グループ代表ディスクの `series_id` を用いる。

#### `disc_kinds` — ディスク種別マスタ

物理形状ではなく、商品内でのディスクの用途区分（本編・特典・ボーナス等）。

| 列名 | 型 | 説明 |
|---|---|---|
| `kind_code` | VARCHAR(32) PK | 種別コード（例: `MAIN`, `BONUS`, `KARAOKE`, `INSTRUMENTAL`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**: なし。運用開始時に Catalog GUI の「マスタ管理」→「ディスク種別」タブから必要なコードだけを登録する設計。`discs.disc_kind_code` は NULL 許容 FK のため、未登録のまま運用しても既存データは破綻しない。

#### `track_content_kinds` — トラック内容種別マスタ

トラックが何を収録しているかを区別する。

| 列名 | 型 | 説明 |
|---|---|---|
| `kind_code` | VARCHAR(32) PK | 種別コード |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**: `SONG`（歌）, `BGM`（劇伴）, `DRAMA`（ドラマ）, `RADIO`（ラジオ）, `LIVE`（ライブ音源／songs マスタ非登録）, `TIE_UP`（タイアップ音源／songs マスタ非登録）, `OTHER`（その他）。

#### `song_music_classes` — 曲の音楽種別マスタ

曲の作品内における役割区分。

| 列名 | 型 | 説明 |
|---|---|---|
| `class_code` | VARCHAR(32) PK | 種別コード |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**: `OP`（オープニング主題歌）, `ED`（エンディング主題歌）, `INSERT`（挿入歌）, `CHARA`（キャラクターソング）, `IMAGE`（イメージソング）, `MOVIE_OP`（映画オープニング主題歌）, `MOVIE_ED`（映画エンディング主題歌）, `MOVIE_INSERT`（映画挿入歌）, `OTHER`（その他）。

> 映画主題歌は `MOVIE_OP` / `MOVIE_ED` / `MOVIE_INSERT` の 3 種に分けて持つ。`display_order` の付番は `OP=1 / ED=2 / INSERT=3 / CHARA=4 / IMAGE=5 / MOVIE_OP=6 / MOVIE_ED=7 / MOVIE_INSERT=8 / OTHER=99`。

#### `song_size_variants` — 曲のサイズ種別マスタ

歌トラックのサイズ区分。

| 列名 | 型 | 説明 |
|---|---|---|
| `variant_code` | VARCHAR(32) PK | 種別コード |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**: `FULL` / `TV` / `TV_V1` / `TV_V2` / `TV_TYPE_I` ～ `TV_TYPE_V` / `SHORT` / `MOVIE` / `LIVE_EDIT` / `MOV_1` / `MOV_3` / `OTHER`。

#### `song_part_variants` — 曲のパート種別マスタ

歌トラックのパート（ボーカル／カラオケ／コーラス入り／ガイドメロディ入り）区分。

| 列名 | 型 | 説明 |
|---|---|---|
| `variant_code` | VARCHAR(32) PK | 種別コード |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | TINYINT UNSIGNED UNIQUE NULL | 表示順序 |

**初期データ**: `VOCAL` / `INST` / `INST_STR` / `INST_GUIDE` / `INST_CHO` / `INST_CHO_GUIDE` / `INST_PART_VO` / `OTHER`。

#### `persons` / `person_aliases` の名前の照合順序

人物の姓・名・氏名（`persons.family_name` / `given_name` / `full_name`）と、名義の名前・表示用の上書き表記（`person_aliases.name` / `display_text_override`）は、文字コードどおりに比べる照合順序 `utf8mb4_0900_bin` で持つ。画面の字形どおりに異体字セレクタ（例：「真」U+771F＋U+E0100〜）を付けた名義を、付けない名義と別の名前として扱うため（日本語用の `utf8mb4_ja_0900_as_cs_ks` は異体字セレクタを比べるときに無視する）。読み・英語名・備考はほかの表と同じ照合順序のまま。

#### `company_aliases.is_official_name` — 正式名（社名）の名義と商号履歴

企業の名義（`company_aliases`）はクレジットの表記なので、正式名（「株式会社マーベラスAQL」）と通称（「マーベラスAQL」）・略称（「MMV」）が混ざる。`is_official_name` = 1 の名義が正式名（社名）で、クレジットに一度も出ていない昔の正式名もこの印の名義として持つ。正式名の名義は有効期間（`valid_from` / `valid_to`）と前身・後継（`predecessor_alias_id` / `successor_alias_id`）でつなぐ。`companies.name` は、そのつながりのいちばん新しい正式名にそろえる（運用で合わせる。変えると企業詳細の URL が変わり、公開済みの旧 URL は 301 で転送される）。

企業詳細では基本情報の下に「商号履歴」のセクションを置き、正式名の名義を前身・後継のつながりの順（つながりが複数なら開始日の早い順）に「期間 ｜ 商号」の表で出す（期間は「1997.6.25〜2011.9.30」の形）。正式名の名義が 2 つ以上ある企業だけに出す。Catalog の企業名義タブの「正式名（社名）」のチェックで付ける。

#### `company_aliases.display_text_override` — クレジットでの表記

会社・ロゴのエントリを、サイトのクレジットと Catalog のプレビューで名義の名前の代わりにこの字で出す（役職テンプレートから出す会社・ロゴも同じ）。文字の無いロゴを、屋号「プリキュア15周年」のまま「(プリキュア15周年ロゴ)」と出すときなどに使う。リンク先（企業詳細）・集計・企業詳細の名義の一覧・所属や筆頭の会社の表記は名義の名前のまま。NULL は名義の名前で出す。Catalog の企業屋号タブの「クレジット表記」で入れる。

#### `company_aliases.credit_small_suffix` — 画面で小さめの字で出ている末尾

クレジットの表記の末尾のうち、画面で小さめの字で出ている部分（名義「01(ゼロワン)」の「(ゼロワン)」など）。サイトのクレジットでは、出す名前の末尾がこの字と一致するとき、手前の部分だけを企業詳細へのリンクにし、この部分をリンクの後ろに所属の表記と同じ大きさ（`span.credit-small-suffix`、0.8em）で出す。名義の名前は画面の表記のまま持つ。NULL・不一致なら名前全体をそのまま出す。Catalog の画面には欄が無く、SQL で入れる。

#### `company_relations` — 企業・団体どうしの関係

クレジット系の企業・団体（`companies`）どうしの関係を「団体 → 団体」の向きと期間つきで持つ。同じ会社の改名（社名変更・屋号変更）はここでは持たず、`company_aliases` の `predecessor_alias_id` / `successor_alias_id` でつなぐ。社内の部署・編集部・雑誌のように、それ自体がクレジットに載る単位は別の団体として立て、親とこのテーブルでつなぐ（同じ団体の屋号には混ぜない）。

| 列 | 型 | 説明 |
|---|---|---|
| `relation_id` | INT PK AUTO_INCREMENT | 主キー |
| `from_company_id` | INT NOT NULL FK → `companies` | 関係の起点。`PARENT` なら親、`SUCCESSOR` なら前身 |
| `to_company_id` | INT NOT NULL FK → `companies` | 関係の終点。`PARENT` なら子、`SUCCESSOR` なら後継 |
| `relation_kind` | ENUM(`PARENT`,`SUCCESSOR`) | `PARENT`＝所属（持株会社と子会社、会社と部署・編集部・雑誌など）、`SUCCESSOR`＝事業の引き継ぎ（会社分割・合併・事業譲渡など、別法人どうしの系譜） |
| `relation_label` | VARCHAR(32) NULL | 表示の言い回し（「部署」「子会社」「雑誌」「会社分割」など）。NULL なら種類ごとの既定の言葉 |
| `valid_from` / `valid_to` | DATE NULL | 関係の期間（分からなければ NULL） |
| `notes` | TEXT NULL | 備考 |

開始日が終了日より後の行は CHECK 制約で作れない。自分自身を指す行は Catalog の入力画面で作らせない（`from_company_id` / `to_company_id` は外部キーの連動に使うため、MySQL の制約上 CHECK に入れられない）。`(from_company_id, to_company_id, relation_kind, valid_from)` は一意。入力は Catalog の「クレジット系マスタ管理」→ 企業タブ → 「関係…」のダイアログで、選んだ団体から見た「親（所属先）」「子（部署・子会社など）」「前身」「後継」として追加・更新・削除する（その場で DB に反映）。

#### `role_relations` — 役職どうしの関連

別の役職どうしの関連を持つ。役職の系譜（`role_successions`。同じ役職の名前の移り変わりで、集計を 1 つにまとめる）とは別物で、集計は役職ごとに分けたまま、役職詳細の年表に関連する役職の担当を重ねるのに使う（上記「年表」）。

| 列 | 型 | 説明 |
|---|---|---|
| `from_role_code` | VARCHAR PK FK → `roles` | 段階なら前段階の役職。並列なら役職コードの小さいほう |
| `to_role_code` | VARCHAR PK FK → `roles` | 段階なら後段階の役職。並列なら役職コードの大きいほう |
| `relation_kind` | ENUM(`STEP_UP`,`PARALLEL`) | `STEP_UP`＝段階（演出助手 → 演出、動画 → 原画 など。向きあり）、`PARALLEL`＝並列（同じ段で並んで担う役職。絵コンテ ⇔ 演出 など。向きなし） |
| `notes` | TEXT NULL | 備考 |

1 組の役職に関係は 1 つ（PK は from / to の組）。並列は `RoleRelationsRepository.UpsertAsync` が役職コードの小さいほうを from にそろえ、自分自身との組・逆向きの段階・同じ組の段階と並列の重複を弾く（自己ループは `role_successions` と同じく、MySQL の制約上 CHECK に入れられないためアプリ側で弾く）。SiteBuilder は両端を系譜の代表へ寄せ、並列でつながった役職を 1 つの段にまとめてから段どうしの段階を引く（`RoleRelationIndex`）。入力は Catalog の「クレジット系マスタ管理」→ 役職タブ → 「関連…」のダイアログで、選んだ役職から見た「前段階」「並列」「後段階」として追加・削除する（その場で DB に反映）。

#### `product_companies` — 商品社名マスタ

商品（`products`）の発売元（label）／販売元（distributor）として紐付ける**クレジット非依存の社名マスタ**。クレジット系の `companies` / `company_aliases` とは完全に独立した別系統で、屋号系譜（前任/後任）の概念は持たない。1 社 = 1 行、和名・かな・英名のみのシンプル構造。

クレジット側と分離した理由：商品の流通元（レーベル名や販売元名）は「そのレコードのジャケット・帯にどう書かれていたか」のスナップショット名義であり、クレジット集計に混ぜると意味的にズレた合算が起きやすい。商品メタ専用の小さなマスタとして独立させることで、表示・JSON-LD 出力は構造化 ID 経由で安定させつつ、クレジット側の集計は純粋に「作品制作・配給に関与した企業」だけで保てる。

| 列名 | 型 | 説明 |
|---|---|---|
| `product_company_id` | INT PK AUTO_INCREMENT | 主キー |
| `name_ja` | VARCHAR(128) NOT NULL | 社名（日本語） |
| `name_kana` | VARCHAR(128) NULL | かな |
| `name_en` | VARCHAR(128) NULL | 英名 |
| `is_default_label` | TINYINT DEFAULT 0 | 新規商品作成時のレーベル既定（マスタ全体で最大 1 行のみ true） |
| `is_default_distributor` | TINYINT DEFAULT 0 | 新規商品作成時の販売元既定（同上） |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

**インデックス**: `name_ja`、`name_kana`（picker の前方一致 / 部分一致検索向け）。

**FK 制約**: `products.label_product_company_id` / `products.distributor_product_company_id` から参照される。論理削除しても `ON DELETE SET NULL` で商品側の紐付けが外れるだけで、商品自体は残る。

**既定フラグの排他性**: 同フラグが立つ行はマスタ全体で最大 1 行という制約はアプリ側（`ProductCompaniesRepository.InsertAsync` / `UpdateAsync` 内のトランザクション）で担保。フラグを ON で保存しようとすると、他の全行の同フラグを 0 に落としてから対象行を 1 にセットする処理がトランザクション内で実行される。

**運用 UI**: メインメニュー「商品社名マスタ管理...」から CRUD。商品エディタの流通系行から「選択...」ボタンで picker（`ProductCompanyPickerDialog`）が呼ばれて紐付け先 ID をセットする。`NewProductDialog` は起動時に既定フラグ社を `GetDefaultLabelAsync` / `GetDefaultDistributorAsync` で取得し、ReadOnly TextBox に表示する。

#### `products` — 商品

販売単位としての商品。価格・発売日・販売元などの「商品メタ情報」を管理する。複数枚組の場合も 1 商品として扱い、ディスクは `discs` 側で品番単位に分割される。

> **シリーズ列を持たない**: 本テーブルは `series_id` 列を持たない。シリーズ所属は各 `discs` 行の `series_id` で判断する。

| 列名 | 型 | 説明 |
|---|---|---|
| `product_catalog_no` | VARCHAR(32) PK | 代表品番（1 枚物は唯一のディスクの catalog_no、複数枚組は 1 枚目の catalog_no） |
| `title` | VARCHAR(255) | 商品タイトル（日本語） |
| `title_short` | VARCHAR(128) NULL | 略称 |
| `title_en` | VARCHAR(255) NULL | 英語タイトル |
| `product_kind_code` | VARCHAR(32) FK | 商品種別（→ `product_kinds`） |
| `release_date` | DATE | 発売日 |
| `price_ex_tax` | INT NULL | 税抜価格（円） |
| `price_inc_tax` | INT NULL | 税込価格（円） |
| `disc_count` | TINYINT UNSIGNED DEFAULT 1 | ディスク枚数（複数枚組は 2 以上） |
| `label_product_company_id` | INT FK NULL | レーベル（→ `product_companies`、ON DELETE SET NULL） |
| `distributor_product_company_id` | INT FK NULL | 販売元（→ `product_companies`、ON DELETE SET NULL） |
| `amazon_asin_cd` | VARCHAR(16) NULL | Amazon ASIN（物理パッケージ向け：CD/BD/DVD） |
| `amazon_asin_digital` | VARCHAR(16) NULL | Amazon ASIN（デジタル音源向け：Amazon Music の MP3 アルバム） |
| `cover_image_url` | VARCHAR(512) NULL | ジャケット画像 URL（Amazon CDN を直接参照するホットリンク。実体は保存しない） |
| `cover_image_source` | VARCHAR(16) NULL | 画像の取得元コード。`amazon_cd`（Creators API・CD ASIN 由来）／`amazon_digital`（Creators API・デジタル ASIN 由来）の 2 値 |
| `cover_image_fetched_at` | DATETIME NULL | 画像 URL の取得日時（鮮度判定用。AmazonSync は 20 時間経過で再取得） |
| `amazon_ean` | VARCHAR(13) NULL | Amazon の CD の ASIN から取った EAN（JAN）。AmazonSync が画像と同じ取得（`itemInfo.externalIds`）で取り、画像と同じく取り直すたびに入れ替える。商品詳細の構造化データ（Product）の `gtin13` に使い、無ければ CD 系の盤の `mcn`（ほかの商品の盤と同じ値のものは除く）を使う |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

**CHECK 制約:**
- `ck_products_disc_count_pos`: `disc_count ≥ 1`
- `ck_products_price_ex_nonneg` / `ck_products_price_inc_nonneg`: 価格は NULL または 0 以上

> **補足**:
> - 「商品・ディスク管理」画面の商品一覧の既定並び順は `release_date ASC, product_catalog_no ASC`（発売日昇順、同日内は代表品番昇順）。`ProductsRepository.GetAllAsync` がこの順を返す。発売日降順が必要な照合系コード（`DiscMatchDialog` など）からは `GetAllDescAsync` を使う。
> - `price_inc_tax` は同画面の「自動計算」ボタン、もしくは商品保存時の自動補完で発売日と税抜価格から切り捨てで算出される。既存レコードの一括補完は `db/utilities/backfill_products_price_inc_tax.sql` を実行する。

#### `discs` — 物理ディスク

1 枚のディスクを表す。主キーは品番 (`catalog_no`)。複数枚組の場合は各ディスクが別品番を持ち、同じ `product_catalog_no`（代表品番）に紐付く。

> **シリーズ所属**: `series_id` 列はディスクの属性である（同じ商品内でもディスクごとに異なるシリーズを持ち得る）。

| 列名 | 型 | 説明 |
|---|---|---|
| `catalog_no` | VARCHAR(32) PK | 品番（例: アルバム `MJSA-01000` / シングル `MJSS-09000`） |
| `product_catalog_no` | VARCHAR(32) FK | 所属商品の代表品番（→ `products`、CASCADE） |
| `title` | VARCHAR(255) NULL | ディスクタイトル（複数枚組の各ディスクで異なる場合に使用） |
| `title_short` | VARCHAR(128) NULL | 略称 |
| `title_en` | VARCHAR(255) NULL | 英語タイトル |
| `series_id` | INT FK NULL | 所属シリーズ（→ `series`、NULL = オールスターズ扱い、ON DELETE SET NULL、ON UPDATE CASCADE） |
| `disc_no_in_set` | INT UNSIGNED NULL | 組中位置（単品は NULL、複数枚組は 1/2/3...） |
| `disc_kind_code` | VARCHAR(32) FK NULL | ディスク種別（→ `disc_kinds`） |
| `media_format` | ENUM DEFAULT 'CD' | `CD` / `CD_ROM` / `DVD` / `BD` / `DL` / `OTHER` |
| `mcn` | VARCHAR(13) NULL | Media Catalog Number（= JAN/EAN バーコード。CDAnalyzer で取得） |
| `total_tracks` | TINYINT UNSIGNED NULL | 総トラック数（CD-DA 専用。BD/DVD では NULL） |
| `total_length_frames` | INT UNSIGNED NULL | 総尺（CD-DA 専用、1 フレーム = 1/75 秒。BD/DVD では NULL） |
| `total_length_ms` | BIGINT UNSIGNED NULL | 総尺（BD/DVD 専用、ミリ秒精度） |
| `num_chapters` | SMALLINT UNSIGNED NULL | チャプター数（BD/DVD 専用。CD-DA には「チャプター」概念がないため NULL） |
| `volume_label` | VARCHAR(64) NULL | ボリュームラベル（BD/DVD のファイルシステム上のラベル） |
| `cd_text_album_title` / `_performer` / `_songwriter` / `_composer` / `_arranger` / `_message` | VARCHAR NULL | CD-Text のアルバム単位情報（CD のみ） |
| `cd_text_disc_id` | VARCHAR(32) NULL | CD-Text Disc ID |
| `cd_text_genre` | VARCHAR(64) NULL | CD-Text Genre |
| `cddb_disc_id` | VARCHAR(16) NULL | CDDB Disc ID |
| `musicbrainz_disc_id` | VARCHAR(32) NULL | MusicBrainz Disc ID |
| `last_read_at` | DATETIME NULL | CDAnalyzer / BDAnalyzer が最後にこのディスクを読み取った日時 |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |
| `created_at` / `updated_at` | TIMESTAMP | 作成・更新日時 |
| `created_by` / `updated_by` | VARCHAR(64) | 作成・更新ユーザー |

#### `tracks` — ディスク内のトラック

| 列名 | 型 | 説明 |
|---|---|---|
| `catalog_no` | VARCHAR(32) PK(1) FK | 所属ディスク（→ `discs`、CASCADE） |
| `track_no` | TINYINT UNSIGNED PK(2) | トラック番号（1 始まり） |
| `sub_order` | TINYINT UNSIGNED PK(3) DEFAULT 0 | トラック内順序 |
| `content_kind_code` | VARCHAR(32) FK DEFAULT 'OTHER' | 内容種別（→ `track_content_kinds`） |
| `song_recording_id` | INT FK NULL | 歌の録音参照（→ `song_recordings`、`SONG` 時のみ NOT NULL、ON DELETE SET NULL） |
| `song_size_variant_code` | VARCHAR(32) FK NULL | 歌トラックのサイズ種別（→ `song_size_variants`、SONG 時のみ） |
| `song_part_variant_code` | VARCHAR(32) FK NULL | 歌トラックのパート種別（→ `song_part_variants`、SONG 時のみ） |
| `bgm_series_id` | INT FK(1) NULL | 劇伴参照の第1列（シリーズ ID、→ `bgm_cues.series_id`、`BGM` 時のみ NOT NULL） |
| `bgm_m_no_detail` | VARCHAR(255) FK(2) NULL | 劇伴参照の第2列（M番号詳細、→ `bgm_cues.m_no_detail`） |
| `track_title_override` | VARCHAR(255) NULL | トラック固有タイトル上書き |
| `start_lba` | INT UNSIGNED NULL | 開始 LBA（親行のみ） |
| `length_frames` | INT UNSIGNED NULL | 尺（フレーム、親行のみ） |
| `sub_start_frames` | INT UNSIGNED NULL | 1 トラックに複数の曲・版が入っているとき、この行の曲・版がトラックの先頭から何フレーム目で始まるか（1/75 秒。枝番の行にも持てる。分からなければ NULL） |
| `sub_length_frames` | INT UNSIGNED NULL | 1 トラックに複数の曲・版が入っているとき、この行の曲・版の長さ（フレーム。枝番の行にも持てる。分からなければ NULL）。入っていれば、劇伴詳細ページの尺はこの長さで出す。Catalog のトラック編集の「トラック内 開始」「トラック内 長さ」で、枝番 0 の行の値を編集する |
| `isrc` | CHAR(12) NULL | ISRC（親行のみ） |
| `is_data_track` / `has_pre_emphasis` / `is_copy_permitted` | BOOL DEFAULT 0 | CD フラグ（親行のみ） |
| `cd_text_title` / `cd_text_performer` | VARCHAR(255) NULL | CD-Text トラック情報（親行のみ） |
| `notes` | VARCHAR(1024) NULL | 備考 |

**劇伴参照は 2 列複合 FK**: `(bgm_series_id, bgm_m_no_detail) → bgm_cues(series_id, m_no_detail)`。

**CHECK 制約 / トリガー**: INSERT/UPDATE 時に `trg_tracks_bi_fk_consistency` / `trg_tracks_bu_fk_consistency` トリガーが content_kind 一貫性と sub_order ルールを検証する。BEFORE INSERT のチェックには同一 PK の行が既に存在する場合は SIGNAL をスキップするガードがあり、`INSERT ... ON DUPLICATE KEY UPDATE` で BEFORE INSERT が先に発火する際の不当弾きを防ぐ。整合性の最終判定は後続の `trg_tracks_bu_fk_consistency`（BEFORE UPDATE）が保全後の確定値で行う。

#### `track_audio_fingerprints` — CD のトラックの音の特徴量

CDAnalyzer が READ CD で読んだ音から取った指紋（`PrecureDataStars.AudioFingerprint`）と PCM 全体のハッシュ。1 行 = 物理トラック 1 本（`sub_order` は常に 0）。盤どうしの比較（同じ録音か・ミックス違いか・編集違いか）に使う。

| 列名 | 型 | 説明 |
|---|---|---|
| `catalog_no` / `track_no` / `sub_order` | PK FK | トラック（→ `tracks`、CASCADE） |
| `method_version` | TINYINT UNSIGNED | 特徴量の取り方の版（`LandmarkFingerprinter.MethodVersion`）。版が違う指紋どうしは突き合わせない |
| `sample_rate_hz` / `fft_size` / `hop_samples` | INT / SMALLINT / SMALLINT UNSIGNED | 解析の条件（11025 / 512 / 256）。フレーム番号 × `hop_samples` ÷ `sample_rate_hz` が秒 |
| `hash_count` | INT UNSIGNED | 指紋の項目数（1 分あたり 4,000 前後） |
| `duration_ms` | INT UNSIGNED | 読んだ音の長さ（ミリ秒） |
| `pcm_sha256` | CHAR(64) | 読んだ PCM 全体（16 ビット LE ステレオ）の SHA-256（16 進小文字）。同じ音源かをビット単位で見分ける |
| `fingerprint` | LONGBLOB | 指紋のバイト列（1 項目 6 バイト：ハッシュ 3 バイト LE ＋ フレーム番号 3 バイト LE。時刻順。1 分あたり 25 KB 前後） |
| `read_at` | DATETIME | 音を読んだ日時 |

#### `songs` — 歌マスタ（メロディ + アレンジ単位）

| 列名 | 型 | 説明 |
|---|---|---|
| `song_id` | INT PK AUTO_INCREMENT | 曲 ID |
| `title` | VARCHAR(255) | 曲タイトル |
| `title_kana` | VARCHAR(255) NULL | タイトル読み |
| `series_id` | INT FK NULL | 所属シリーズ（→ `series`、NULL = シリーズ横断、ON DELETE SET NULL） |
| `lyricist_name` / `_kana` | VARCHAR(255) NULL | 作詞者 |
| `composer_name` / `_kana` | VARCHAR(255) NULL | 作曲者 |
| `arranger_name` / `_kana` | VARCHAR(255) NULL | 編曲者 |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

> 音楽種別 `music_class_code` は `song_recordings` 側で保持する設計。同一曲のカバーやアレンジが「主題歌→キャラソン」のように文脈で種別を変えるケースを表現するため、種別を録音単位で管理する。

> `songs.*_name` / `song_recordings.singer_name` / `bgm_cues.composer_name`・`arranger_name` のフリーテキストは、構造化クレジット（`song_credits` / `song_recording_singers` / `bgm_cue_credits`）がまだ無い曲・録音・劇伴のためのフォールバック。サイトは画面表示だけでなく、meta description・OGP カード・JSON-LD・使用曲リストの副題といった平文の出力先でも、役職ごとに構造化行があればそれだけを使い、1 行も無い役職に限ってフリーテキストを使う（平文化は `CreditText` に集約。書式は画面表示と同じで、キャラ歌唱は「キャラ(CV:声優)」）。曲・録音・劇伴とも、構造化した役職のフリーテキスト（名前と読み）を空にする（読みは名義の `name_kana` に移す。劇伴の商品ページは曲ごとに構造化行があればそれを使う）。

> `song_credits.role_label_text` は、盤に印刷された作家の役職の表記（「原詞」など）。役職名（`roles.name_ja`）と違うときだけ、その役職の連名の先頭行（`credit_seq` がいちばん小さい行）に入れる（`SongCreditRoles.LabelTextOf`）。サイトは楽曲詳細・楽曲一覧のカード・盤のトラック・主題歌の行・OGP カード・meta description の役職の表記をこの文字にし（リンク先は役職のまま）、人物ページ・役職詳細・統計などの集計は役職のまま。Catalog の歌管理は表記のある役職の連名に〔表記〕を添えて見せ、連名を編集し直しても表記を先頭行に引き継ぐ（表記そのものの入力欄は持たない）。

> `song_credits.affiliation_company_alias_id` / `affiliation_text` は、盤に印刷された作家の所属（「岡部啓一(MONACA)」の MONACA）。会社マスタの名義（`company_aliases`）に紐付けるのを基本とし、マスタに無い所属だけ自由記述に入れる。サイトは楽曲詳細・楽曲一覧のカード・盤のトラック・エピソードや作品の主題歌の行で名義のあとに「（MONACA）」を薄字で添え（盤スタッフの所属と同じ `music-credit-affiliation`。会社名義なら企業詳細へリンク）、同じ所属が続く連名は最後の名義のあとにだけ添える（`SongCreditAffiliation`）。劇伴の作家連名（`bgm_cue_credits`）の所属も同じ部品で組む（共通の形は `IAffiliatedPersonCredit`）。meta description・OGP カードの平文にも添える。各話のクレジット画面の主題歌カード（役職テンプレ）には添えない（画面の表記どおりにするため）。企業詳細の「所属スタッフのクレジット」には、その会社を所属とする作家を歌として載せる（根拠の盤はその曲の録音が最初に入った商品）。Catalog の歌管理の作詞・作曲・編曲・メドレー編曲の編集ダイアログで、名義ごとに所属（会社名義の選択か自由記述）を入れる。

> `song_credits.affiliation_display` は、所属の出し方（既定 `NAME_WITH_COMPANY`）。`NAME_WITH_COMPANY` は名義のあとに所属を添える（「藤本 記子（Nostalgic Orchestra）」）。`COMPANY_ONLY` は名義を出さず所属の会社名だけを出す（盤に「作詞・作曲・編曲：Nostalgic Orchestra」とだけ載っているとき。データは作詞・作曲＝藤本 記子、編曲＝福富 雅之、所属＝Nostalgic Orchestra で持つ）。`NAME_ONLY` は所属を持ったまま名義だけを出す（盤には名前だけだが、実質はその団体の仕事のとき）。どれもデータは人物＋所属なので、人物詳細・/creators の集計は人物の仕事として数え、企業詳細の所属スタッフにも載る。所属の会社名だけを出す行は、会社名のあとに実際の人物を小さい括弧で添える（「Nostalgic Orchestra（藤本 記子）」）。人物が 1 人に決まれば会社名の文字をその人物の詳細へリンクし、同じ所属の会社名だけの行が連名で続いて人物が 2 人以上になるときは、会社名は 1 回だけ出して企業詳細へリンクし、括弧の名前をそれぞれ人物の詳細へリンクする（区切りも出さない）。所属が引けない（会社名義が消えたなど）ときは名義に戻す（健全性チェックの E2 で見つける）。盤のトラック・楽曲詳細・楽曲一覧のカード・主題歌の行・平文（meta description・OGP カード）は同じ部品 `SongCreditAffiliation.BuildNamesHtml` / `BuildNamesText` で組み、盤のトラック行・楽曲一覧のカードでは表示が同じ役職どうしがまとまる（作詞・作曲＝藤本 記子、編曲＝福富 雅之なら「[作詞][作曲] Nostalgic Orchestra（藤本 記子）」と「[編曲] Nostalgic Orchestra（福富 雅之）」）。OGP カードの画像では、人物の括弧をクレジットに無い補足として小さい補助色の字で間を空けて描く（`OgCardNote.Wrap` で包んだ部分を `OgCardRenderer` の流し込みが描き分ける）。構造化データ（JSON-LD）では所属の会社名だけの行も実際の人物を `Person` として出す。役職テンプレ（各話・映画のクレジット画面）では所属を添えないが、所属の会社名だけを出す行は会社名義を出し（画面も団体名だけの表記のため。企業詳細へリンク）、そのあとに実際の人物の括弧を添える。「作詞・作曲・編曲が同じ」「作曲と編曲が同じ」の条件は会社名どうしで比べ、その条件で 1 行にまとめたときは、まとめた役職ぶんの人物を役職つきで並べる（「作詞・作曲・編曲：Nostalgic Orchestra（作詞・作曲：藤本 記子、編曲：福富 雅之）」。同じ人の役職は「・」でまとめ、人の間は「、」。人物が 1 人なら名前だけ）。Catalog の作家の編集ダイアログでは、所属の欄の「所属の出し方」で選ぶ（グリッドの所属の列に〔会社名だけ〕〔名義だけ〕を添える）。

> `song_recording_singers.role_code` は `VOCALS`（歌）・`BACKING_VOCALS`（コーラス）・`DIALOGUE`（台詞：歌わずに曲中のセリフだけで参加する出演者）・`SPOKEN_WORD`（語り：盤に「語り：」と載る担当）の 4 役を持つ。書式は 3 役とも同じ（キャラは「キャラ(CV:声優)」。ただし同じ役の連名にその声優が人物として名前で出ているときは「(CV:声優)」を省き、「工藤 真由 with フェアリートーン」のように出す。データの声優はそのまま持つ。`SongRecordingSingerDisplay.OmitCv`）で、楽曲詳細・商品詳細のトラック行・エピソード／シリーズの主題歌欄に歌 → コーラス → 台詞 → 語りの順で並ぶ（リポジトリの読み込みも歌 → コーラス → そのほかの役職の順）。`/creators/roles/vocals/` の担当曲数に数えるのは `VOCALS` だけ。

> `song_recording_singers.slash_voice_person_alias_id` は、キャラ歌唱（`CHARACTER_WITH_CV`）の行の 2 人目の声優（→ `person_aliases`、任意）。1 つのキャラを姿によって 2 人の声優が演じる歌唱（「ハリハム・ハリー(CV:野田順子／福島 潤)」）で、1 人目を `voice_person_alias_id`、2 人目をこの列に入れる。`PERSON` の行では NULL（CHECK `ck_srs_kind_columns`）。サイトは楽曲詳細・商品詳細のトラック行・主題歌の行・OGP カード・meta description で「キャラ(CV:声優1 / 声優2)」と半角空白つきの「 / 」で並べ、2 人目も人物詳細へリンクする。人物詳細の音楽クレジット・歌唱一覧（`/creators/singers/`。キャラ × 声優の組ごとの行）・`/creators/roles/vocals/` の担当曲数・クレジットの逆引き（`CreditInvolvementIndex`）では、2 人目の声優も 1 人目と同じに数える。「(CV:…)」を省く決まり（`SongRecordingSingerDisplay.OmitCv`）は、2 人とも同じ連名に人物として名前で出ているときだけ省く。Catalog の歌マスタ管理の歌唱者クレジット編集では、「CV(声優)」の下の「2人目のCV」の欄で選ぶ（「クリア」で外す）。劇伴の歌い手（`bgm_cue_singers`）とユニットのメンバー（`person_alias_members`）は 2 人目の声優を持たない。

#### `song_medley_parts` — メドレーの中の曲

メドレーの曲の中の曲を、順序付きの対応表として 1 行 = メドレーの中の 1 曲で持つ。PK は `(medley_song_id, part_seq)`。

| 列名 | 型 | 説明 |
|---|---|---|
| `medley_song_id` | INT FK | メドレーの曲（→ `songs`、ON DELETE CASCADE） |
| `part_seq` | TINYINT UNSIGNED | メドレーの中で何曲目か（1 始まり）。同じ原曲が何度出てもよい |
| `source_song_id` | INT FK NULL | 原曲（→ `songs`、ON DELETE SET NULL）。版違いは表記どおりの版の曲を指す。原曲が DB に無いときは NULL |
| `notes` | TEXT NULL | 備考 |

> 原曲の曲名・作詞・作曲・編曲は原曲（`songs` / `song_credits`）から引くので、この表は原曲への紐付けだけを持つ。メドレー全体の編曲は `song_credits` の役職 `MEDLEY_ARRANGEMENT`「メドレー編曲」で持ち、編曲（`ARRANGEMENT`）とは別の役職として集計する（役職詳細 `/creators/roles/medley_arrangement/` は作詞・作曲・編曲と同じ専用集計）。
>
> サイトは、曲詳細の基本情報に「メドレー編曲」のバッジ（色は編曲と同じ緑系）を足し、メドレーの曲には「収録曲」（原曲の曲名（原曲へのリンク）と、原曲の作詞・作曲・編曲のバッジの行を順に並べる。楽曲の一覧のカードでは同じ一覧を開け閉めの枠 `<details class="songs-card-medley">`「収録曲（N 曲）」に包んで添える）、原曲には「このメドレーに入っています」（メドレーへのリンク）の節を出す。原曲の作家はメドレーの作家として数えない。メドレー編曲は、盤のトラックの作家の行、シリーズ・エピソードの主題歌の行、クレジットのテンプレの主題歌（`{MEDLEY_ARRANGER}`、既定の描画では「メドレー編曲:」の行）、OGP カード、人物詳細の音楽クレジット（作詞・作曲・編曲の区分）にも出る。入力は Catalog の「歌管理」の曲の構造化クレジットの「メドレー編曲」（連名）と「メドレーの中身」（`SongMedleyPartsEditDialog`。原曲を行ごとに選び、上下で並べ替え、保存で丸ごと差し替え）

#### `music_credits` — 音盤の音楽クレジット

音盤のブックレットに載る音楽クレジット（演奏・コーラス等 / レコーディング / 音盤製作）を 1 行 = 1 名義で持つ。紐付け先は `target_kind` で次のいずれか 1 つに決まり、対応する列だけを埋める（CHECK `ck_music_credits_target`）。

- `SONG`：曲（伴奏の演奏者など、曲に共通のクレジット。録音をやり直した版は別の曲として登録する運用なので、伴奏の演奏者は曲に付く）
- `SONG_RECORDING`：録音（カバー等、録音ごとに違うクレジット）
- `BGM_SESSION`：劇伴の録音セッション（→ `bgm_sessions`）
- `PRODUCT`：商品（音盤製作のスタッフ。録音側のスタッフでも、どの録音の担当か割り振れないものはここ）

| 列名 | 型 | 説明 |
|---|---|---|
| `music_credit_id` | INT PK AUTO_INCREMENT | |
| `target_kind` | ENUM('SONG','SONG_RECORDING','BGM_SESSION','PRODUCT') | 紐付け先の種類 |
| `song_id` / `song_recording_id` / `bgm_series_id` + `bgm_session_no` / `product_catalog_no` | NULL FK | 紐付け先（`target_kind` に対応する列だけ） |
| `role_code` | VARCHAR(32) FK | 役職（→ `roles`。区分は `roles.music_credit_group`） |
| `credit_seq` | SMALLINT UNSIGNED | 紐付け先の中での表示順（盤の並び） |
| `entry_kind` | ENUM('PERSON','CHARACTER','COMPANY','TEXT') | 名義の種類 |
| `person_alias_id` / `character_alias_id` / `company_alias_id` | NULL FK | 名義（`entry_kind` に対応する列だけ） |
| `raw_text` | VARCHAR(255) NULL | TEXT のときの表記 |
| `printed_text` | VARCHAR(255) NULL | 盤の印刷表記が名義の表記と違うとき（ローマ字・大文字小文字・空白・誤記）の印刷どおりの表記。記録用で、サイトには出さない（名義の表記で出す） |
| `is_misprint` | TINYINT(1) | `printed_text` が誤記なら 1 |
| `role_label_text` | VARCHAR(64) NULL | 盤の役職の印刷表記（Guiter / Condu / レコーディングコーディネイト 等）。役職そのものは 1 つにまとめ、表記の違いをここに残す（記録用で、サイトには出さない） |
| `ensemble_note` | VARCHAR(64) NULL | 編成の注記（Tp.3 / 86443 / ×8 / 302st.304st. 等）。サイトでは役職名に括弧で添える。演奏系の役職（楽器・指揮など）のバッジは役職名の前に絵文字を付ける（`MusicCreditViewBuilder.BadgeLabel`。専用の絵文字が無い楽器は、金管は 🎺、木管は 🪈、ハープは 🎻 で代用） |
| `affiliation_company_alias_id` / `affiliation_text` | NULL | 所属（屋号が名義マスタにあれば前者、無ければ後者） |
| `affiliation_logo_id` | NULL | 所属がロゴで出ているときのロゴの版（`logos.logo_id`）。TV の OP・ED の「（ABC）」「（ADK）」など。所属の会社は `affiliation_company_alias_id` で持ち、サイトのクレジットと Catalog のプレビューは今までどおり会社名のテキストリンクで出す（ロゴの版は表示に使わない）。一括入力では屋号の後ろに `#lg<logo_id>` を付けて `(ABC#lg16)` と書く |
| `preceding_separator` | VARCHAR(8) NULL | 直前の名義との区切り（／ , & 等）。無ければ「、」で出す |
| `source_product_catalog_no` | VARCHAR(32) NULL FK | このクレジットの根拠にした盤（→ `products`）。サイトでは「出典：」として添える |

> `roles.music_credit_group` は音楽クレジットの区分（`WRITING`=作詞・作曲・編曲 / `PERFORMANCE`=演奏・コーラス等 / `RECORDING`=レコーディング / `RELEASE`=音盤製作）。NULL は本編クレジットだけで使う役職。作詞・作曲・編曲（`song_credits` / `bgm_cue_credits`）と歌唱（`song_recording_singers`）の役職もこの区分を持ち、サイトの音楽クレジット欄はこの区分で小見出しを分ける。ストリングス編曲（`STRINGS_ARRANGEMENT`）とオーケストラ編曲（`ORCHESTRA_ARRANGEMENT`）は作家なので `song_credits` に作詞・作曲・編曲と並べて持ち、楽曲詳細の基本情報で編曲の後ろにこの順で出す（役職詳細ページは無いので役職名はリンクしない）。曲の見出しに出るコーラス（「コーラス／ぷりきゅあ5」など）は `song_recording_singers` のまま、ブックレットのミュージシャン欄のコーラスは `music_credits` に入れる。

#### `song_recordings` — 歌の歌唱者バージョン

| 列名 | 型 | 説明 |
|---|---|---|
| `song_recording_id` | INT PK AUTO_INCREMENT | 録音 ID |
| `song_id` | INT FK | 親曲（→ `songs`、CASCADE） |
| `singer_name` / `singer_name_kana` | VARCHAR(1024) NULL | 歌唱者 |
| `variant_label` | VARCHAR(128) NULL | 自由ラベル（歌唱者バリエーションの補助表記） |
| `music_class_code` | VARCHAR(32) FK NULL | 音楽種別（→ `song_music_classes`）。録音単位で保持する |
| `youtube_url` | VARCHAR(1024) NULL | 公式 YouTube 動画 URL。楽曲詳細の録音セクションとシリーズ詳細の主題歌カードに埋め込む |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

#### `person_alias_members` — ユニット名義の構成メンバー

ユニット名義（`person_aliases` に 1 行だけあり、`persons` 行も `person_alias_persons` リンクも持たない名義）の中身を順序付きで持つ。メンバーは人物名義（PERSON）またはキャラクター名義（CHARACTER）。ユニットのネスト（ユニットがユニットを内包）と自己参照は DB トリガで禁止。Catalog の「クレジット系マスタ管理」→ 人物名義タブの「ユニットメンバー編集...」で編集する。

| 列名 | 型 | 説明 |
|---|---|---|
| `parent_alias_id` | INT PK FK | ユニット名義（→ `person_aliases`、CASCADE） |
| `member_seq` | TINYINT PK | 並び順（1 始まり） |
| `member_kind` | ENUM('PERSON','CHARACTER') | メンバー種別 |
| `member_person_alias_id` | INT FK NULL | PERSON メンバーの人物名義（→ `person_aliases`） |
| `member_character_alias_id` | INT FK NULL | CHARACTER メンバーのキャラ名義（→ `character_aliases`） |
| `member_voice_person_alias_id` | INT FK NULL | CHARACTER メンバーを演じる声優の名義（→ `person_aliases`、任意）。PERSON メンバーでは NULL（CHECK） |
| `member_slash_character_alias_id` | INT FK NULL | CHARACTER メンバーの「/」で並べるもう一方のキャラ名義（→ `character_aliases`、任意）。変身前と変身後を並べる「夢原のぞみ/キュアドリーム(CV:三瓶由布子)」の後者で、声優は `member_voice_person_alias_id` を共有する。PERSON メンバーでは NULL（CHECK） |
| `notes` | TEXT NULL | 備考 |

歌唱者（`song_recording_singers`）の PERSON 行にユニット名義を置くと、サイトの表記は既定ではユニット名のまま（例：「うちやえゆか with Splash Stars」）で、メンバーの中身は出さない。その行の `expand_unit_members` を 1 にすると、ユニット名の後ろにメンバーを「（メンバー1、メンバー2…）」と括弧書きで展開する（キャラメンバーは「キャラ/相方キャラ(CV:声優)」、人物メンバーは人物名。各名前はそれぞれの詳細ページへリンク）。例：歌「ぷりきゅあ5（夢原のぞみ/キュアドリーム(CV:三瓶 由布子)、…）」。同じユニットでも、歌の行では展開し、コーラスの行では名前だけ出す、のように行ごとに選べる（Catalog の歌唱者編集の「ユニットのメンバーを展開して表示」）。楽曲詳細・商品詳細・主題歌欄の表示と、meta description・JSON-LD などの平文も同じ形になる。エピソード詳細・作品詳細のクレジット表記（役職テンプレの `{SINGER}` / `{CHORUS}`）だけは、画面の書き方に合わせて「トロピカる部（ファイルーズ あい・花守 ゆみり・…）」のようにメンバーの名前（キャラのメンバーは声優）を「・」でつなぎ、全角の括弧で添える。ただし楽曲詳細の録音ごとの「歌」だけは、展開しない行にもメンバーを同じ書式の括弧書きで少し小さい字（`span.unit-members-hidden`）で添え、誰が歌ったかをたどれるようにする。一方で歌唱関与の集計ではユニットをメンバーへ展開する（`BuildContextLookupExtensions.ExpandSingerParticipants`）。PERSON メンバーは人物として、CHARACTER メンバーはキャラクターとして（声優が紐付いていれば声優にも。「/」で並べるもう一方のキャラ名義があればそれも）その録音を歌ったものとして扱い、人物詳細・キャラクター詳細の「楽曲」、`/creators/roles/vocals/` の担当曲数、主題歌経由のエピソード関与（`CreditInvolvementIndex`）のいずれにも載る。

#### `bgm_sessions` — 劇伴の録音セッションマスタ

シリーズごとに `session_no` を `1, 2, 3, ...` と採番する。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) FK | 所属シリーズ（→ `series`、ON DELETE RESTRICT） |
| `session_no` | TINYINT UNSIGNED PK(2) DEFAULT 1 | シリーズ内のセッション番号 |
| `session_name` | VARCHAR(128) NOT NULL | セッション名（劇伴詳細ページの h2 見出しに採用） |
| `caption` | VARCHAR(255) NULL | 劇伴詳細ページのセッション見出し横に小さく添える補足説明（録音日・スタジオ名等の自由テキスト）。NULL なら見出しに span 自体を出さない。閲覧 UI 専用の表示テキストで、検索や絞り込みの対象とはしない |
| `notes` | TEXT NULL | 備考（内部メモ用途。公開 UI には出ない） |

#### `bgm_sections` — 録音セッション内のセクション

サントラ封入の BGM リストにある小見出し（「<アイテム関連BGM>」「<情景描写BGM>」等）を表す、`bgm_sessions` の子テーブル。`(series_id, session_no)` ごとに `section_no` を `1, 2, 3, ...` と採番し、セッション内の表示順を兼ねる。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) | 所属シリーズ |
| `session_no` | TINYINT UNSIGNED PK(2) | 所属セッション（`(series_id, session_no)` で → `bgm_sessions`、ON DELETE RESTRICT） |
| `section_no` | TINYINT UNSIGNED PK(3) | セッション内のセクション番号（表示順） |
| `section_name` | VARCHAR(128) NOT NULL | セクション名（劇伴詳細ページのセッション内の h3 小見出しに採用） |
| `notes` | TEXT NULL | 備考（内部メモ用途。公開 UI には出ない） |

#### `bgm_cues` — 劇伴の音源 1 件 = 1 行

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) FK | 所属シリーズ（→ `series`、ON DELETE RESTRICT） |
| `m_no_detail` | VARCHAR(255) PK(2) | M 番号の詳細表記 |
| `session_no` | TINYINT UNSIGNED FK DEFAULT 1 | 録音セッション番号（→ `bgm_sessions`） |
| `section_no` | TINYINT UNSIGNED NULL | 所属セクション番号。`(series_id, session_no, section_no)` の複合 FK で → `bgm_sections`（ON DELETE RESTRICT）なので、別セッションのセクションには所属できない。NULL はセクション無し。1 セッション内で所属ありと所属なしを混在させない運用で、混在していると SiteBuilder がビルド時に警告し、所属なしの音源をセッション先頭にまとめて出す |
| `m_no_class` | VARCHAR(64) NULL | グループ化用 M 番号 |
| `menu_title` | VARCHAR(255) NULL | キューのメニュー名 |
| `composer_name` / `_kana` | VARCHAR(255) NULL | 作曲者 |
| `arranger_name` / `_kana` | VARCHAR(255) NULL | 編曲者 |
| `length_seconds` | SMALLINT UNSIGNED NULL | 尺（秒） |
| `notes` | TEXT NULL | 備考 |
| `is_temp_m_no` | TINYINT NOT NULL DEFAULT 0 | 仮 M 番号フラグ。`m_no_detail` が `_temp_034108` のような内部管理用のダミー番号であることを示す |
| `is_missing` | TINYINT NOT NULL DEFAULT 0 | 欠番フラグ。番号としては存在するが音源が制作されていない。メニューは判明していれば入り、作曲・編曲・尺は持たない。公開サイトでは曲数・バージョン数・劇伴件数から除き、劇伴詳細ではグレーのカードで区別して出す（映画の `movie_bgm_cues.is_missing` と同じ意味） |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

**インデックス**:
- `ix_bgm_cues_class (series_id, m_no_class)`
- `ix_bgm_cues_session (series_id, session_no)`
- `ix_bgm_cues_section (series_id, session_no, section_no)`

#### `bgm_cue_credits` — 劇伴の作家

劇伴の曲（`bgm_cues`）の作曲・編曲の連名。1 行は名義の行（`entry_kind` = `PERSON`）か、名義を持たない文字だけの行（`TEXT`。「不詳」など、人物にできない作家の表記）。名義の行は歌の作家（`song_credits`）と同じ所属と所属の出し方を持てる（サントラに「福富雅之(Nostalgic Orchestra)」のように印刷されているとき）。行の種類と名義・文字・所属の列の整合性はトリガー（`trg_bgm_cue_credits_bi_consistency` / `_bu_consistency`）で担保する。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) | 所属シリーズ |
| `m_no_detail` | VARCHAR(255) PK(2) | M 番号。`(series_id, m_no_detail)` の複合 FK で → `bgm_cues`（ON DELETE CASCADE / ON UPDATE CASCADE） |
| `credit_role` | VARCHAR(64) PK(3) FK | 役職（→ `roles`。`COMPOSITION` / `ARRANGEMENT`） |
| `credit_seq` | TINYINT UNSIGNED PK(4) | 役職ごとの連名の順（1 始まり） |
| `entry_kind` | ENUM('PERSON','TEXT') NOT NULL DEFAULT 'PERSON' | 行の種類 |
| `person_alias_id` | INT NULL FK | 名義（→ `person_aliases`、ON DELETE RESTRICT）。`PERSON` の行で必須、`TEXT` の行では NULL |
| `raw_text` | VARCHAR(255) NULL | `TEXT` の行の表記（空文字不可）。`PERSON` の行では NULL |
| `preceding_separator` | VARCHAR(8) NULL | seq>=2 の行で前の名義との区切り（空ならサイトは「、」） |
| `affiliation_company_alias_id` | INT NULL FK | 名義に添える所属の会社名義（→ `company_aliases`、ON DELETE SET NULL）。`TEXT` の行では NULL |
| `affiliation_text` | VARCHAR(64) NULL | 会社マスタに無い所属の自由記述（会社名義があればそちらを使う）。`TEXT` の行では NULL |
| `affiliation_display` | ENUM('NAME_WITH_COMPANY','COMPANY_ONLY','NAME_ONLY') NOT NULL DEFAULT 'NAME_WITH_COMPANY' | 所属の出し方。意味は `song_credits.affiliation_display` と同じ（名義＋所属 / 所属の会社名だけ / 名義だけ） |
| `notes` | TEXT NULL | 備考 |
| `created_at` / `updated_at` / `created_by` / `updated_by` | 監査列 | |

サイトでは、所属と文字の行を次の所に出す。どれも所属の畳み方は歌の作家と同じ部品（`SongCreditAffiliation`）で、名義は人物詳細へリンクし、文字の行はリンクなしの文字で出す。

- 商品詳細のトラック行：「[作曲] 名義（所属）」の形（`TrackCreditHtmlBuilder.BuildBgmCueCreditsSegmentsHtml`）。作曲と編曲の名前の並び（所属を含む）が同じなら「[作曲][編曲]」とバッジを並べて 1 回だけ出す
- 劇伴詳細（`/bgms/{作品}/`）の曲のカード：構造化行のある役職は登録順（`credit_seq`）の名義に所属を添えて出す（人物が 1 人に決まる名義は人物詳細へリンク）。作曲と編曲の名前の並びが同じなら 1 つにまとめる。構造化行の無い役職はフリーテキストのまま。作曲・編曲のバッジは、セッションの音源のある曲の過半が同じ顔ぶれなら、セッションの見出しの下に 1 回だけ出し、違う顔ぶれの曲のカードにだけ出す
- 各話の BGMリストの作曲・編曲の札：「[作曲][編曲] 名義（所属）」の形（`EpisodeGenerator.BuildBgmCueStaffBadgesHtml`）。作曲と編曲の名前の並びが同じなら札を並べて 1 回だけ出す。構造化行の無い役職はフリーテキストのまま
- 企業詳細の「所属スタッフのクレジット」：所属の会社名義を持つ行を、その劇伴のセッションへの劇伴として載せる（根拠の盤はその劇伴が最初に入った商品）

出さない所：`/bgms/` の一覧と劇伴詳細の見出しの主要スタッフ（担当割合の集計）・劇伴詳細の OGP カードと meta description は名義だけで、所属を添えない。文字の行は人物にならないので、主要スタッフの集計・人物詳細の音楽クレジット・`/creators/` の集計・クレジットの逆引き（`CreditInvolvementIndex`）・商品の作曲者の集計には数えない。所属の会社名だけを出す行に所属が無いものは健全性チェックの E3 で拾う。

Catalog では「劇伴マスタ管理」の構造化クレジットで、作曲・編曲の「編集...」から入れる（所属の欄と「文字の行」の欄を持つ作家の編集ダイアログ。文字の行にチェックすると、名義・所属の欄の代わりに文字を入れる）。

#### `bgm_cue_singers` — 劇伴の歌い手

劇伴の曲（`bgm_cues`）の中で声を出す人・キャラ（サントラに「スキャット：キュアミラクル(CV:高橋李依)、…」のように載る歌い手）の連名。列の意味は歌の録音の歌唱者 `song_recording_singers` と同じで、`billing_kind` = `PERSON`（人物・ユニットの名義）/ `CHARACTER_WITH_CV`（キャラ ＋ 声優）、スラッシュの相方・区切り・所属・ユニットのメンバー展開を持つ。役職（`role_code`）は主に `SCAT`（スキャット）で、`VOCALS`（歌）・`BACKING_VOCALS`（コーラス）も入れられる。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) | 所属シリーズ |
| `m_no_detail` | VARCHAR(255) PK(2) | M 番号。`(series_id, m_no_detail)` の複合 FK で → `bgm_cues`（ON DELETE CASCADE / ON UPDATE CASCADE。M 番号の付け替えに付いていく） |
| `role_code` | VARCHAR(64) PK(3) FK | 役職（→ `roles`） |
| `singer_seq` | TINYINT UNSIGNED PK(4) | 役職ごとの連名の順（1 始まり） |
| `billing_kind` ほか | | `song_recording_singers` と同じ（`person_alias_id` / `character_alias_id` / `voice_person_alias_id` / `slash_person_alias_id` / `slash_character_alias_id` / `preceding_separator` / `affiliation_text` / `expand_unit_members` / `notes`。種別ごとの必須列は同じ CHECK 制約）。2 人目の声優（`slash_voice_person_alias_id`）は持たない |

サイトは、商品詳細のトラック行で劇伴の作曲・編曲の後ろに「[スキャット] キャラ(CV:声優)」の形で並べ、劇伴詳細（`/bgms/{作品}/`）ではその曲のカードのスタッフの行に作曲・編曲に続けて出す（表記と名義のリンクは歌の歌唱者と同じ `SingerHtmlBuilder`。バッジはリンクしない）。人物・ユニット詳細の音楽クレジットでは「歌唱」（コーラスだけなら「コーラスのみ」）の区分の劇伴の枠に、シリーズごとの 1 行（役職のバッジ ＋「劇伴 N曲」、劇伴詳細へリンク）で出し、キャラ歌唱の声優・ユニットのメンバーの名義でも拾う。キャラクター詳細では「歌」のセクションの曲のカードに続けて、劇伴のカード（メニュー・シリーズ・M 番号。劇伴詳細のその曲へリンク）を並べる。歌唱一覧（`/creators/singers/`）・歌唱系の役職詳細の担当曲数と、話数ごとの関与には数えない（歌の曲・録音の単位で数えるため）。Catalog の「劇伴管理」では、構造化クレジットの欄の「歌い手」で役職（スキャット / 歌 / コーラス）を選んで「編集...」を押し、歌の歌唱者と同じダイアログで連名を入れる。

#### `musical_works` — 曲（著作物）

歌でも劇伴でもない、JASRAC に登録された曲だけを入れる表（例：メドレーの劇伴の中にだけ出てくる曲で、どの盤にも単独では入っていないもの）。歌は `songs`、劇伴は `bgm_cues` で持ち、ここには入れない。劇伴の曲からは `bgm_cue_source_parts` で参照する。

| 列名 | 型 | 説明 |
|---|---|---|
| `work_id` | INT PK AUTO_INCREMENT | 曲（著作物）の ID |
| `title` | VARCHAR(255) NOT NULL | 曲名 |
| `title_kana` | VARCHAR(255) NULL | 曲名の読み |
| `jasrac_work_code` | VARCHAR(16) NULL UNIQUE | JASRAC の作品コード（例 `242-0576-1`） |
| `iswc` | VARCHAR(20) NULL UNIQUE | ISWC（例 `T-927.548.991-3`） |
| `notes` | TEXT NULL | 備考 |
| `created_at` / `updated_at` / `created_by` / `updated_by` | 監査列 | |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

#### `musical_work_credits` — 曲（著作物）の作家

曲（著作物）の作家の連名。列は `bgm_cue_credits` と同じ流儀（所属・文字の行の列は持たない）で、役職は歌の作家（`song_credits`）と同じ役職コード。PK は `(work_id, credit_role, credit_seq)`。

| 列名 | 型 | 説明 |
|---|---|---|
| `work_id` | INT PK(1) FK | 曲（著作物）（→ `musical_works`、ON DELETE CASCADE） |
| `credit_role` | VARCHAR(32) PK(2) FK | 役職（→ `roles`。`LYRICS` / `COMPOSITION` / `ARRANGEMENT` など） |
| `credit_seq` | TINYINT UNSIGNED PK(3) | 役職ごとの連名の順（1 始まり） |
| `person_alias_id` | INT FK NOT NULL | 名義（→ `person_aliases`） |
| `preceding_separator` | VARCHAR(8) NULL | 前の名義との区切り（2 人目以降。空なら「、」） |
| `notes` | TEXT NULL | 備考 |

#### `bgm_cue_source_parts` — 劇伴の曲が使っている曲

劇伴の曲（`bgm_cues`）が使っている曲を、曲の中で流れる順に持つ対応表（1 行 = 使われている 1 曲。例：歴代の主題歌をつないだメドレーの劇伴）。使われている曲は歌（`source_song_id`）か曲（著作物）（`source_work_id`）のどちらか一方だけを入れる（CHECK `ck_bgm_cue_source_parts_one_source`）。PK は `(series_id, m_no_detail, part_seq)`。

| 列名 | 型 | 説明 |
|---|---|---|
| `series_id` | INT PK(1) | 劇伴の曲のシリーズ |
| `m_no_detail` | VARCHAR(255) PK(2) | M 番号。`(series_id, m_no_detail)` の複合 FK で → `bgm_cues`（ON DELETE CASCADE / ON UPDATE CASCADE。M 番号の付け替えに付いていく） |
| `part_seq` | TINYINT UNSIGNED PK(3) | 劇伴の曲の中で何曲目に流れるか（1 始まり）。同じ曲が何度出てもよい |
| `source_song_id` | INT FK NULL | 使われている歌（→ `songs`、ON DELETE RESTRICT） |
| `source_work_id` | INT FK NULL | 使われている曲（著作物）（→ `musical_works`、ON DELETE RESTRICT） |
| `notes` | TEXT NULL | 備考 |

> 曲名・作家は参照先（歌は `songs` / `song_credits`、曲（著作物）は `musical_works` / `musical_work_credits`）から引くので、この表は参照だけを持つ。使われている歌・曲（著作物）は、ここから参照されている間は消せない（MySQL では CHECK に使う列の外部キーに CASCADE / SET NULL を付けられないため RESTRICT）。
>
> サイトは、劇伴詳細（`/bgms/{作品}/`）のその曲のカードと、商品詳細のその劇伴のトラックの枠（編集でつないだ枝番の曲も同じ）に、開け閉めの枠「使われている曲（N 曲）」（既定は閉じる）を置き、流れる順の番号付きリストで曲名と作家を並べる（`BgmCueSourcePartsHtmlBuilder`）。歌は曲名を曲詳細へリンクし、作詞・作曲・編曲のバッジの行を商品詳細の歌のトラックと同じ組み立てで出す。曲（著作物）は単独のページを持たないので、曲名はリンクせず、作家のバッジの行（名義は人物詳細へリンク、バッジは劇伴の作曲・編曲と同じくリンクしない）をその場に出す。歌の曲詳細には「この劇伴に使われています」の節を出し、劇伴の曲の表記（M 番号とメニュー。仮 M 番号の曲はメニュー、それも無ければ収録盤のトラック名）を劇伴詳細のその曲のカードへリンクして、シリーズ名を薄色で添える（開始年は複数のシリーズが並ぶときだけ）。人物・ユニット詳細の音楽クレジットでは、曲（著作物）の作家を「作詞・作曲・編曲」の区分の劇伴の枠に、曲ごとの 1 行（役職のバッジ ＋ 曲名 ＋「〇〇の劇伴で使用」、劇伴詳細のその曲のカードへリンク）で出す。役職詳細（`/creators/roles/{lyrics,composition,arrangement}/`）の担当曲数には数えない（歌の曲だけを数えるため）。Catalog に編集画面は無く、データは SQL で入れる。

#### `song_recording_bgm_assignments` — SONG ↔ BGM 両性紐付け中間テーブル

1 つの `song_recordings`（特定のアレンジ・テイク・歌唱者構成での録音）が「歌として収録された」のと同時に「劇伴としても扱う」二重性質を持つ場合に、当該録音と劇伴 cue（`bgm_cues`）の N:M 関係を表現する。`tracks.content_kind_code` は `'SONG'` / `'BGM'` を排他選択する仕様（`trg_tracks_bi/bu_fk_consistency` で強制）のまま据置で、SONG なのに BGM 性も併せ持つ追加の関係をこの中間テーブルで表現する。

| 列名 | 型 | 説明 |
|---|---|---|
| `song_recording_id` | INT PK(1) FK | 参照先録音 ID（→ `song_recordings`、ON DELETE CASCADE / ON UPDATE CASCADE） |
| `song_size_variant_code` | VARCHAR(32) PK(2) FK NOT NULL DEFAULT '_ANY' | 適用サイズコード（→ `song_size_variants.variant_code`、ON DELETE RESTRICT / ON UPDATE CASCADE）。実サイズ（`FULL` / `TV` / `SHORT` / 等）または sentinel `_ANY`（サイズ区別なく適用） |
| `song_part_variant_code` | VARCHAR(32) PK(3) FK NOT NULL | 適用パートコード（→ `song_part_variants.variant_code`、ON DELETE RESTRICT / ON UPDATE CASCADE）。実パート（`VOCAL` / `INST` / 等）または sentinel `_ANY`（パート区別なく適用） |
| `bgm_series_id` | INT PK(4) FK(1) | 参照先 cue のシリーズ ID（→ `bgm_cues.series_id`、ON DELETE RESTRICT / ON UPDATE CASCADE） |
| `bgm_m_no_detail` | VARCHAR(255) PK(5) FK(2) | 参照先 cue の M 番号詳細表記（→ `bgm_cues.m_no_detail`） |
| `created_at` / `updated_at` / `created_by` / `updated_by` | 監査列 | レコード作成・更新の日時と識別子 |

**インデックス**:
- `ix_srba_cue (bgm_series_id, bgm_m_no_detail)` — cue 側からの逆引き
- `ix_srba_part (song_part_variant_code)` — パートコード絞り込み用
- `ix_srba_size (song_size_variant_code)` — サイズコード絞り込み用

**運用ルール**:
- 録音単位で「劇伴としても扱う」紐付けを 1 行ずつ追加する。1 録音は複数の M ナンバーに紐付き得る（メドレートラック等）。
- パート違いで紐付く M ナンバーが変わるケース（VOCAL 版と INST 版で別 M ナンバー）に対応するため、`song_part_variant_code` を PK に含めて副キー化する。
- パート区別なく適用したい紐付けは sentinel `_ANY` を入れる。`song_part_variants` マスタにあらかじめ `variant_code='_ANY'` / `name_ja='(指定なし)'` の sentinel 行を投入しておく必要がある（マイグレ SQL が `INSERT ... ON DUPLICATE KEY UPDATE` で冪等に挿入する）。
- 同じ録音でもサイズ違いの版（フルサイズと短い版など）で紐付く M ナンバーが変わるケースに対応するため、`song_size_variant_code` も PK に含めて副キー化する。サイズ区別なく適用したい紐付けは sentinel `_ANY`（`song_size_variants` マスタに `variant_code='_ANY'` / `name_ja='(指定なし)'` の sentinel 行を投入済み）を入れる。
- パート・サイズとも、`_ANY` の行はトラック側の値に関わらず（NULL も含めて）当たり、実コードを指定した行はトラック側の値が一致するトラックにだけ当たる。サイズ（またはパート）が未登録（NULL）のトラックを実コード指定の紐付けに当てたいときは、トラック側に実コードを登録する（NULL 既定マッチ方式は採らない）。
- 編集 UI は WinTools 側にまだ用意していないため、現状は手動 SQL での運用。

**トリガー** `trg_tracks_bu_block_kind_change_when_srba`:
`tracks.content_kind_code` を `SONG` から別の値（`BGM` / `DRAMA` / `RADIO` / `JINGLE` / `CHAPTER` / `OTHER`）に変えようとする UPDATE で、当該 `song_recording_id` が中間テーブルに紐付いていれば `SIGNAL SQLSTATE '45000'` で拒否する。先に中間テーブルの対応行を手動で削除してから種別変更する運用とし、「中間テーブルに紐付いた録音が SONG ではないトラックを指している孤児状態」を構造的に防ぐ。

**表示側の利用**:
- 劇伴詳細ページ `/bgms/{slug}/` の cue カード収録盤リストに、この中間テーブル経由で紐付くトラック（SONG）も含まれる（`BgmCueRecordingsLoader.LoadAsync` の SQL が `UNION ALL` で 2 系統に分かれ、第 2 系統が中間テーブル経由で SONG トラックを拾う）。
- 商品詳細ページ `/products/{catalog}/` の SONG トラックカードで、当該録音が中間テーブルに紐付いていれば、歌の役職クレジット行の下に追加メタ行として「シリーズ略記 + Mナンバー [メニュー]（→劇伴詳細リンク）」が出る。
- 同じく商品詳細トラックカードの番号バッジが、SONG（赤）+ BGM（緑）の斜め分割塗りに変わって両性であることを示す。

#### `video_chapters` — BD/DVD チャプター

Blu-ray / DVD の物理チャプター情報を格納する表。

| 列名 | 型 | 説明 |
|---|---|---|
| `catalog_no` | VARCHAR(32) PK(1) FK | 所属ディスクの品番（→ `discs`、CASCADE） |
| `chapter_no` | SMALLINT UNSIGNED PK(2) | チャプター番号 |
| `title` | VARCHAR(255) NULL | チャプタータイトル |
| `part_type` | VARCHAR(32) NULL FK | パート種別（→ `part_types`） |
| `start_time_ms` | BIGINT UNSIGNED | プレイリスト先頭からの開始時刻（ミリ秒） |
| `duration_ms` | BIGINT UNSIGNED | チャプターの長さ（ミリ秒） |
| `playlist_file` | VARCHAR(128) NULL | パース元のプレイリストファイル名 |
| `source_kind` | ENUM('MPLS','IFO','MANUAL') NOT NULL | パース元の種別 |
| `notes` | VARCHAR(1024) NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

**インデックス**: `ix_video_chapters_part_type (part_type)`

#### `bd_*` — Blu-ray の情報（ディスク ID が鍵）

Blu-ray の BDMV 管理ファイル（暗号化されていない範囲）から読めるものを片っ端から貯める表。鍵は `CERTIFICATE/id.bdmv` のディスク ID（16 バイトの 16 進。無い盤や 0 で埋まっている盤は `index.bdmv`・`MovieObject.bdmv`・全 `.mpls` の SHA-256 の先頭 16 バイトで代用し `disc_id_source = HASH`）で、商品・盤の登録を前提にしない。品番との結びつきは `bd_discs.catalog_no`（→ `discs`、任意）。BDAnalyzer が盤単位で「全削除 → 置換」で投入し、`bd_discs` を消すと子はすべて消える（上記「B. BD/DVD の登録」4）。時刻はミリ秒、コード値は規格のまま。

| テーブル | キー | 主な列 |
|---|---|---|
| `bd_discs` | `disc_id` | `disc_id_source`（ID_BDMV / HASH）・`org_id`・`volume_label`・`bdmt_name` / `bdmt_language` / `bdmt_thumbnail_count`（`META/DL/bdmt_*.xml`。日本語を優先）・`index_video_format` / `index_frame_rate`・`first_playback_kind` / `top_menu_kind`（NONE / HDMV / BDJ）・`title_count` / `playlist_count` / `clip_count` / `m2ts_total_bytes`・`has_aacs`・`has_bdj` / `bdjo_count` / `jar_count`・`sound_effect_count`（`AUXDATA/sound.bdmv`）・`series_id`（当てた作品 → `series`）・`catalog_no`・`first_read_at` / `last_read_at` |
| `bd_titles` | `disc_id`, `title_no`（0=最初の再生、65535=トップメニュー、1〜） | `object_kind`（HDMV / BDJ）・`access_type`・`playback_type`・`mobj_no`・`bdjo_file`・`playlist_file`（ムービーオブジェクトの最初の PlayPL 系の命令が再生するプレイリスト） |
| `bd_movie_objects` | `disc_id`, `mobj_no` | `resume_intention`・`menu_call_mask`・`title_search_mask`・`command_count`・`playlist_file` |
| `bd_movie_object_commands` | `disc_id`, `mobj_no`, `cmd_seq` | `opcode_hex`（命令 4 バイトの 16 進）・`dst_operand`・`src_operand`。命令は解かずに生のまま持つ（PlayPL 系の判定だけ：1 バイト目は上位から「オペランド数 3 ビット・グループ 2 ビット＝0〔分岐〕・副グループ 3 ビット＝2〔再生〕」、2 バイト目の下位 4 ビット≦2〔PlayPL / PlayPLatPlayItem / PlayPLatMark〕。例：PlayPL = `22800000`、JumpTitle = `21810000`） |
| `bd_playlists` | `disc_id`, `playlist_file`（`00000.mpls`） | `duration_ms`（PlayItem の in/out の合計）・`play_item_count`・`sub_path_count`・`mark_count`・`playback_type`（1=連続、2=ランダム、3=シャッフル）・`uo_mask`（操作禁止マスク 64 ビット）・`playlist_kind`（EPISODE / PLAY_ALL / FEATURE〔作品単位の本編。映画など〕 / BONUS / MENU / OTHER。NULL=未判定）・`episode_id`（本編 1 話のとき）・`series_id`（FEATURE のときの作品。併映と続いているときは親の映画、3 本立ては親のまとまり） |
| `bd_play_items` | `disc_id`, `playlist_file`, `item_seq` | `clip_file`（`00001.m2ts`）・`codec_id`・`in_time_ms` / `out_time_ms`（クリップ内の再生区間）・`playlist_offset_ms`（プレイリスト時間軸での開始位置）・`connection_condition`（1=通常、5/6=シームレス）・`stc_id` |
| `bd_playlist_marks` | `disc_id`, `playlist_file`, `mark_seq` | `mark_type`（1=Entry〔チャプター〕、2=Link）・`play_item_ref`・`time_ms`（その PlayItem のクリップ内の時刻）・`entry_es_pid`・`duration_ms`。全マークの生データ |
| `bd_chapters` | `disc_id`, `playlist_file`, `chapter_no` | `start_time_ms` / `duration_ms`（Entry マークで区切った生の区間。プレイリスト時間軸。話の最後のチャプターには 1 秒の余白が付く）・`chapter_kind`（EPISODE_PART / FEATURE〔作品単位の本編〕 / BLANK / BONUS / OTHER。NULL=未判定）・`series_id`（FEATURE のチャプターが当たる作品。併映と続いているときは本編か併映か）・`episode_id` / `episode_seq`（当てた話のパート → `episode_parts`。削除時 SET NULL） |
| `bd_sub_paths` | `disc_id`, `playlist_file`, `sub_path_seq` | `sub_path_type`・`is_repeat`・`sub_play_item_count`・`first_clip_file` |
| `bd_clips` | `disc_id`, `clip_file` | `presentation_start_ms` / `presentation_end_ms`（最初・最後の STC シーケンスの提示時刻）・`ts_recording_rate`（バイト/秒）・`source_packets`（192 バイト単位）・`application_type`・`clip_stream_type`・`file_size_bytes`（`STREAM/xxxxx.m2ts` の大きさ。中身は暗号化されていて読まない） |
| `bd_clip_streams` | `disc_id`, `clip_file`, `stream_pid` | `stream_kind`（VIDEO / AUDIO / PG / IG / TEXT / OTHER）・`coding_type`（0x1B=H.264、0x02=MPEG-2、0x80=LPCM、0x81=AC-3、0x82=DTS、0x90=PG 字幕、0x91=IG、0x92=テキスト字幕 …）・`video_format`（1=480i、2=576i、3=480p、4=1080i、5=720p、6=1080p、7=576p）・`frame_rate`（1=23.976、2=24、3=25、4=29.97、6=50、7=59.94）・`audio_presentation`（1=モノラル、3=ステレオ、6=マルチチャンネル、12=ステレオ＋マルチ）・`sampling_rate`（1=48 kHz、4=96 kHz、5=192 kHz、12=48/192 kHz、14=48/96 kHz）・`language`（ISO 639-2） |

PlayItem が参照するのに CLIPINF の無いクリップは、`bd_clips` に属性が空の行を立てて外部キーを満たす。同じ PID が複数のプログラムに出るときは 1 行だけ持つ。`CLIPINF` の EP マップ（1 クリップで数千〜数万行）と `BACKUP/` は記録しない。`.m2ts` の中身（映像・音声）は暗号化されていて読まない。

---

### 書籍系テーブル

音楽商品（`products` / `discs`）とは独立した系統。書籍には品番に相当する自然キーが無い（ISBN は紙のみで Kindle 版には無い）ため、`books` は代理キー `book_id` を主キーとする。同一書籍の紙版と Kindle 版は別 ASIN が振られるので、ASIN・表紙 URL・価格を 2 系統で持って 1 レコードに束ねる。Kindle 版が存在しない特装版のような別商品は、通常版とは独立した書籍として登録する。

#### `book_genres` — 書籍ジャンルマスタ

| 列名 | 型 | 説明 |
|---|---|---|
| `genre_code` | VARCHAR(32) PK | ジャンルコード（例: `SETTING_BOOK`, `MOOK`, `COMIC`, `PICTURE_BOOK`） |
| `name_ja` | VARCHAR(64) | 日本語名 |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `display_order` | INT UNIQUE | 表示順序 |

**初期データ**: 設定資料集 / ファンブック / ムック / 画集・イラスト集 / 絵本 / コミカライズ / ノベライズ / 楽譜・スコア / 雑誌増刊・別冊 / ガイドブック / ぬりえ・シール・知育 / その他 の 12 種。

#### `book_credit_roles` — 書籍役職マスタ

アニメクレジットの `roles` とは別系統。`roles` に混ぜると `/creators/roles/` の集計へ書籍役職が流れ込むため分けてある。

| 列名 | 型 | 説明 |
|---|---|---|
| `role_code` | VARCHAR(32) PK | 役職コード（例: `AUTHOR`, `SUPERVISOR`, `ILLUSTRATOR`） |
| `name_ja` | VARCHAR(64) | 日本語名（著 / 監修 / イラスト …） |
| `name_en` | VARCHAR(64) NULL | 英語名 |
| `amazon_role_type` | VARCHAR(64) NULL | Creators API `contributors[].roleType` の対応値。取り込み時の役職自動判定に使う |
| `display_order` | INT UNIQUE | 表示順序 |

**初期データ**: 著 / 原作 / 監修 / 編集 / 構成・執筆 / イラスト / 表紙イラスト / デザイン / 撮影 / 翻訳 / 企画 / その他 の 12 種。

#### `books` — 書籍

| 列名 | 型 | 説明 |
|---|---|---|
| `book_id` | INT PK AI | 書籍 ID |
| `title` / `title_kana` / `title_en` | VARCHAR(255) | 書名・読み・英題 |
| `publisher_product_company_id` | INT NULL FK | 出版社（`product_companies` を流用） |
| `release_date` | DATE NOT NULL | 代表発売日（紙があれば紙、電子のみなら配信日） |
| `release_date_kindle` | DATE NULL | Kindle 版が後日配信のときの配信日 |
| `isbn13` | CHAR(13) UNIQUE NULL | ISBN-13（紙のみ）。Amazon `externalIds.eans` 由来 |
| `c_code` | CHAR(5) NULL | Cコード（`C` + 数字 4 桁）。書籍 JAN の 2 段目（`192` + Cコード + 税抜価格 5 桁 + チェックデジット）はこれと `price_ex_tax` から導いて表示し、列は持たない |
| `magazine_code` | VARCHAR(8) NULL | 雑誌コード（5 桁-月号 2 桁）。ムック・増刊・別冊向け。月号に年を含まないため一意にしない |
| `periodical_code` | VARCHAR(18) UNIQUE NULL | 定期刊行物コード（雑誌 JAN。`491` 始まり 13 桁 + 価格アドオン 5 桁、区切り無し） |
| `page_count` | SMALLINT UNSIGNED NULL | ページ数 |
| `binding_text` | VARCHAR(64) NULL | 装丁の生表記（ムック / 大型本 / 単行本（ソフトカバー）等） |
| `trim_size` | VARCHAR(32) NULL | 判型（A4 / B5 / 新書判 等） |
| `price_ex_tax` / `price_inc_tax` | INT NULL | 紙の定価（税抜 / 税込）。Amazon からは取り込まず人手で入れる。サイトには価格として出さない（税抜は書籍 JAN の 2 段目を導くのに使う） |
| `has_print` / `has_kindle` | TINYINT(1) | 版の存在フラグ。少なくとも一方が 1（CHECK） |
| `amazon_asin_print` / `amazon_asin_kindle` | VARCHAR(16) NULL | 紙 / Kindle の ASIN |
| `cover_image_url_print` / `cover_image_url_kindle` | VARCHAR(512) NULL | 表紙画像 URL（Amazon CDN ホットリンク、実体は保存しない） |
| `cover_image_source` | VARCHAR(16) NULL | 表示採用ソース（`amazon_print` / `amazon_kindle`）。既定は Kindle 優先（電子は事業者アップの正規画像が確実で、紙は絶版書で出品者の撮影画像が混ざりうる） |
| `cover_image_show_both` | TINYINT(1) | 詳細ページで両方の書影を並べるか |
| `cover_image_fetched_at` | DATETIME NULL | 表紙取得日時（鮮度判定用。AmazonSync は 20 時間経過で再取得） |
| `official_url` | VARCHAR(1024) NULL | 公式ページ URL |
| `notes` | TEXT NULL | 備考 |
| `is_deleted` | TINYINT DEFAULT 0 | 論理削除フラグ |

#### `book_series` / `book_genre_links` — 所属（多対多）

`book_series` は 1 冊が複数シリーズにまたがる合同本・オールスターズ本に対応するための多対多。行が 1 件も無い書籍はシリーズ横断として扱う（`discs.series_id IS NULL` と同義）。`book_genre_links` は「ムック かつ 設定資料集」のような複数ジャンルに対応し、索引カードのバッジに出す 1 件を `is_primary` で指す（1 冊 1 行の排他性はアプリ側で担保）。

#### `book_credits` — 書籍クレジット

| 列名 | 型 | 説明 |
|---|---|---|
| `book_credit_id` | INT PK AI | クレジット行 ID |
| `book_id` | INT FK | 書籍 |
| `role_code` | VARCHAR(32) FK | 役職（`book_credit_roles`） |
| `person_alias_id` | INT NULL FK | 人物名義（`person_aliases`）。マスタに無い相手は NULL |
| `credit_text` | VARCHAR(255) NULL | フリーテキスト表記。誌面表記が名義と異なる場合の併記にも使う |
| `display_order` | INT | 同一書籍内の並び順 |
| `amazon_source_role` | VARCHAR(64) NULL | 取り込み由来の追跡用（Creators API の role / roleType 生値） |

`person_alias_id` と `credit_text` は少なくとも一方が必須（CHECK `ck_book_credits_alias_or_text`）。この CHECK があるため `person_alias_id` の FK には参照アクションを付けていない（MySQL 8 は参照アクションで書き換わる列を CHECK に含められない）。サイト側では名義に紐付く行だけがリンクになり、フリーテキストは下線なしの平文で出る。

**運用 UI**: メインメニュー「書籍管理...」から CRUD（`BooksEditorForm`）。左が書籍一覧（書名・ISBN・雑誌コード・定期刊行物コードの絞り込み付き）、右がタブ 3 枚（基本情報 / シリーズ・ジャンル / クレジット）。シリーズとジャンルはチェックリストで多対多を編集し、代表ジャンルはチェック済みの中から選ぶ。「Amazon 検索...」ボタンは `AmazonProductSearchDialog` を書籍モード（紙 / Kindle の 2 系統、代表書影は Kindle 優先）で開き、選んだ ASIN を欄へ反映する。書影は保存済みの書籍に限りその場で画像列だけを更新する（他項目は保存ボタンまで書き込まない）。紙の定価は Amazon から取り込まない方針のため、本フォームが唯一の入力口になる。Cコード（`C` + 4 桁）・雑誌コード（5 桁-月号 2 桁）・定期刊行物コード（`491` 始まり 18 桁、空白・ハイフンは除いて保存）は保存時に書式を確かめる。

**Amazon から取り込める属性**: Creators API の拡張リソースで、寄与者（ロール付き全件）・出版社・ページ数・装丁・出版日・ISBN・カテゴリが取れる。ISBN-13 は `externalIds.eans` から採り、接頭辞 978 / 979 を持つものだけを受け入れる（ムック等では書籍 JAN が返るため）。**紙の価格は取り込まない**：`offersV2` が返すのは現在の出品価格であって定価ではなく、絶版書ではマーケットプレイスの中古値が乗る。Kindle の価格も取り込まない：Amazon の売値で、Creators API 使用要件は画像でない内容の保存を最長 24 時間に限り、表示するなら取得時刻と免責の文を隣に出すよう求める。サイトは書籍の価格（紙・Kindle とも）を詳細ページ・一覧・ホームのカード・OGP カードのどこにも出さない。

---

### ぷちきゅあ系テーブル

ショートアニメ「ぷちきゅあ」（YouTube で配信、サブタイトルなし、スタッフは動画の概要欄に記載）の話・動画・スタッフを持つ 4 表。放送の話（`episodes`）と画面のクレジット（`credits` から始まる 6 階層）には入れない。人物・企業/団体の名義だけ既存の `person_aliases` / `company_aliases` につなぐ。行は SQL で入れる（マイグレーションは `db/migrations/v1.22.1_add_petitcure_tables.sql`）。

#### `petitcure_episodes` — 話

| 列名 | 型 | 説明 |
|---|---|---|
| `petitcure_episode_id` | INT PK AUTO_INCREMENT | 話の ID |
| `series_id` | INT FK → `series` | 作品 |
| `ep_no` | SMALLINT UNSIGNED | 作品の中の話数（`series_id` と組で一意） |
| `title_decoration` | VARCHAR(255) NULL | YouTube の題に付く飾りの言葉（「【おやすみ用】眠れない夜に…」など） |

#### `petitcure_videos` — YouTube の動画

| 列名 | 型 | 説明 |
|---|---|---|
| `video_id` | VARCHAR(16) PK | YouTube の動画 ID（大文字小文字を区別） |
| `channel` | ENUM | `PETITCURE`（ぷちきゅあ公式チャンネル）/ `PRECURE_OFFICIAL`（プリキュア公式YouTubeチャンネル）/ `TOEI_ANIMATION` |
| `video_kind` | ENUM | `MAIN`（通常の動画）/ `SHORT`（ショート動画） |
| `title_text` | VARCHAR(255) | YouTube の題（そのまま） |
| `published_at` | DATETIME | 公開の時刻（日本時間、秒まで） |
| `duration_seconds` | INT UNSIGNED NULL | 長さ（秒） |
| `description_text` | TEXT NULL | 概要欄の全文（スタッフの出典。サイトには出さない） |
| `fetched_at` | DATETIME NULL | 題・概要欄を取った日時 |

#### `petitcure_video_episodes` — 動画 ↔ 話

`video_id` と `petitcure_episode_id` の組（PK）。1 本に 2 話入る動画は 2 行になる。

#### `petitcure_video_staff` — 動画の概要欄のスタッフ

| 列名 | 型 | 説明 |
|---|---|---|
| `staff_id` | INT PK AUTO_INCREMENT | 行の ID |
| `video_id` | VARCHAR(16) FK → `petitcure_videos` | 動画 |
| `display_order` | SMALLINT UNSIGNED | 概要欄の中の並び順（`video_id` と組で一意） |
| `role_label_text` | VARCHAR(64) | 概要欄の役職名（書かれたまま。「コンテ・演出」など） |
| `role_code` | VARCHAR(64) NULL FK → `roles` | 役職マスタの役職（使っていない。役職は書かれたままの文字で出す） |
| `name_text` | VARCHAR(255) | 概要欄の名前（書かれたまま） |
| `person_alias_id` | INT NULL FK → `person_aliases` | 人物の名義 |
| `company_alias_id` | INT NULL FK → `company_aliases` | 企業/団体の名義（人物の名義と両方は埋めない。参照アクション付きの列は CHECK に使えないので登録側で守る） |
| `affiliation_text` | VARCHAR(255) NULL | 名前に添えた所属（書かれたまま。括弧は除く） |
| `affiliation_company_alias_id` | INT NULL FK → `company_aliases` | 所属の企業/団体の名義 |

### ディスク照合ロジック

CDAnalyzer / BDAnalyzer の DB 連携では、メディアごとに専用の照合メソッドが用意されている。

**CD-DA（`DiscRegistrationService.FindCandidatesForCdAsync`）**: TOC の完全一致で検索する。複数枚組（BOX）は全ディスクが同一 MCN（商品バーコード）を共有し Disc 2 を Disc 1 に誤マッチさせる危険があるため、CD-DA 照合では MCN を照合キーに用いない（引数は互換のため受け取るが不使用）:

1. **CDDB Disc ID 一致で候補を絞る**（`discs.cddb_disc_id`）
2. **TOC 完全一致の盤だけを残す**: `total_length_frames` と、全トラック（`tracks.sub_order = 0`）の `start_lba` がトラック番号順にすべて 1 フレームも違わないこと

CDDB Disc ID は「トラック開始秒の各桁の和 % 255・総秒数・トラック数」を 8 桁に詰めた値で、中身の違う盤でも一致することがある（4 曲入りで総尺が同じ秒数のシングルどうしなど）ため、ID だけでは照合を確定させない。TOC はディスクに記録されたデータで読むたびに変わらないため、ずれは許容しない（初回盤と通常盤で数十フレームずれている盤も別の盤として見分ける）。初回盤と通常盤が同じマスターからプレスされて TOC まで同一の場合は区別できないので、複数候補として `DiscMatchDialog` に並べ、利用者が選ぶ。1 件も残らなければ未該当として新規登録に進む。

**BD/DVD（`DiscRegistrationService.FindCandidatesForVideoAsync`）**: MCN / CDDB は取れないため、TOC 曖昧のみ:

- `num_chapters` 完全一致 AND `total_length_ms` ±1000 ms（≒ ±1 秒）

CD と BD/DVD で照合メソッドを分離しているのは、単一メソッドで兼用すると BD/DVD の尺を CD-DA の 1/75 秒フレームに換算する必要があり、意味論の混乱と尺精度の劣化（約 13ms 単位への丸め）を招くため。

### シリーズ紐付けの運用

ディスクのシリーズ所属は以下の経路で設定:

1. **新規登録時**: CDAnalyzer / BDAnalyzer → `NewProductDialog` でシリーズを選択。ダイアログの `SelectedSeriesId` が新規作成される `disc.SeriesId` に適用される
2. **後から編集**: Catalog GUI の「商品・ディスク管理」画面 → ディスク詳細の「シリーズ」コンボで変更・保存

### title_char_stats JSON スキーマ

`TitleCharStatsBuilder.BuildJson()` が生成する JSON の構造:

```json
{
  "norm": "NFKC+jpn-fix+ellipsis",
  "chars": { "カ": 1, "ト": 1, "ピ": 1, "ロ": 1, "本": 1, "立": 1 },
  "length": { "graphemes": 18, "codepoints": 19, "unique_graphemes": 17 },
  "spaces": 1,
  "version": 1,
  "categories": {
    "Emoji": 0, "Kanji": 2, "Latin": 6, "Other": 0, "Punct": 2,
    "Digits": 2, "Symbols": 0, "Hiragana": 2, "Katakana": 4
  }
}
```

| フィールド | 説明 |
|---|---|
| `version` | スキーマバージョン（現在は常に 1） |
| `norm` | 適用した正規化: NFKC + 日本語固有修正（波ダッシュ統一）+ 三点リーダ復元 |
| `length.codepoints` | Unicode コードポイント数 |
| `length.graphemes` | 書記素クラスタ数（空白を除く） |
| `length.unique_graphemes` | ユニーク書記素数 |
| `spaces` | 空白文字数（カウント対象外） |
| `categories` | カテゴリ別の書記素数 |
| `chars` | 各文字の出現回数（空白を除く） |

---

## 変更履歴

各バージョンの変更履歴は [`CHANGELOG.md`](CHANGELOG.md) を参照。

## ライセンス

[MIT License](LICENSE) © 2025 Shota (SHOWTIME)
