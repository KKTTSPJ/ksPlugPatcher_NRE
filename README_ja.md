# ksPlugPatcher_NRE

[English](README.md) / 日本語

Koikatsu Sunshine（KKS）用の BepInEx プラグインです。ksPlug / ksPlugVR と、それに関係するゲーム本体の不具合（主に NullReferenceException）を、外から回避します。
KK の kPlug に対する `kPlugPatcher_InviteChrID` の KKS・ksPlug 版にあたります（ksPlug は同じ名前のキャラを招待できる作りのため、招待の改名の機能はありません）。

- 対象: `KoikatsuSunshine` / `KoikatsuSunshine_VR`（CharaStudio は対象外）
- 対応する版: ksPlug・ksPlugVR 1.6.7〜1.7.6（1.7.4〜1.7.6 は、当てているメソッドが 1.7.3 と変わっていないことを確認。1.7.5・1.7.6 はゲームでは動かしていません）
- 実機で確認した版: ksPlug 1.7.0（通常版、効果の測定）、ksPlug 1.7.3（通常版: H・着替え・招待メニュー・キャラの影）、ksPlugVR 1.7.3（H・招待の一覧・タイトルのメニュー・着替え・キャラメニュー・衣装メニュー・キャラの影）。
- 0.14.0〜0.17.1 で加えた回避策（モーションのコントローラーの使い回し・足場・床の当たり判定・男性の招待キャラの声）は、ksPlug 1.7.3 の通常版で確認しています。VR は確認していません。
- 0.17.3〜0.17.5（BetterPenetration の揺れものを止めない、男性の招待キャラの消音の警告の解消、JOIN の人数の制限）は、使用者が ksPlug 1.7.x の通常版で確認しています（`DisableGuestDynamicBones` を有効にしても BP が動く、余計なログが出ない、3 人目の JOIN で重ならない）。VR は確認していません。
- 版: 0.17.5
- 関連: ksPlug の招待キャラのペアに KKS_BetterPenetration を適用する [ksPlug_BP_GuestBridge](https://github.com/KKTTSPJ/ksPlug_BP_GuestBridge)（別のプラグイン。BP を使う場合に併用できます）。
- ksPlug の作者向けの情報（英語）: [docs/KSPLUG_ISSUES.md](docs/KSPLUG_ISSUES.md)。不具合ごとの例外のスタック・原因・ksPlug の中での直し方の案をまとめています。

## 1. 解決する問題

| 問題 | 原因 | 回避策 |
|---|---|---|
| H で、ゲージが上がっていないのに絶頂が繰り返される（絶頂ループ） | ゲーム本体の `ParentObjectCtrl`（H の小物の表示）が、衣装の読み直しなどで破棄された小物を確かめずに触って例外を出し、絶頂の終わりの処理（ゲージを0に戻す）が実行されない | `Visible` / `VisibleObi` / `Proc` / `ProcObi` を、破棄済みの小物を飛ばす同じ処理に置き換える（**ゲーム本体へのパッチ**） |
| H の間、毎フレーム例外が出続ける | ksPlug の `ColDefsManager`（当たり判定の表示）・`BellyCtrl`（お腹の膨らみ）・`CtrlBones`（体位ごとのボーンの補正）が、体の作り直しで破棄されたオブジェクトやボーンを持ち続ける。お腹の膨らみ・ボーンの補正も止まる | 破棄済みを一覧から取り除く・同じ名前のボーンを探し直す（`CtrlBones` は ksPlug 自身のボーン探しを呼び直す） |
| フリーH などで、H に入るたびにメモリが数GB増える | ksPlug の招待メニューが、全キャラカードを拡張データまで完全に読み込み、H の間ずっと保持する（カード約330枚の環境で Mono +7GB 前後） | 一覧には名前・性格と顔画像だけの軽量版を置き（必要な部分だけを読む部分読み込み）、招待する瞬間にそのカードだけを完全に読み直す |
| 招待する人数が増えるほど重くなる | ゲーム本体の揺れもの（DynamicBone）の計算が招待キャラの分だけ増え、フレームが遅いと1フレームに最大3回計算するため悪循環になる | 招待キャラの揺れものの計算を止める・1フレームの計算回数を1回に抑える |
| ksPlug でキャラを交代すると、表情がセリフと合わない | ksPlug の交代は声のリストだけを読み直し、H の表情のリストが H の開始時の性格のまま残る | 声のリストの読み直しが終わったとき、表情のリストも同じ性格で読み直す |
| H の途中で設定画面の「タイトルへ」を使うと、招待したキャラがストーリーや次の H に残る。タイトルで毎フレーム例外が出て、次の H を終えられなくなる | 設定画面の「タイトルへ」は H の終わりの処理を通らないため、ksPlug が H の状態のまま残り、招待キャラ・H の制御が破棄されない（通常版の ksPlug。ksPlugVR は自分で戻す） | タイトルを読んだときに H の状態が残っていれば、ksPlug 自身の処理で H の外の状態に戻す（招待キャラは ksPlug が H の終わりと同じく片付ける）。前の H の残りで H の終わりの処理が例外になるときの保険も入れる |
| 奉仕の途中で、「出すよ」などの吹き出しのボタン・終了ボタン・体位のメニューが押せなくなり、先に進めない | ゲーム本体の不具合。速さのパッドを押した瞬間と、H の処理の切り替わり（Idle → ループ）が同じフレームになると、ゲームが「声の終わりを待つ」状態（voiceWait）を立てたまま戻さない。この間、H のボタンはすべて押せない | H が既に進んでいるときに立った voiceWait を戻す。待つ声もクリックも無いのに3秒続いたときも戻す（**ゲーム本体へのパッチ**、通常版のみ） |
| 一部のキャラで、表情が変わるたびに例外が出る | ksPlug が顔のマテリアルを確かめずに頬の色などを変える。顔のマテリアルが無いキャラ（特定の頭の MOD のカードなど）で例外になり、表情の処理の後半が飛ぶ | マテリアルが無いときだけその変更を飛ばし、残りの処理は実行する |
| 人数が増えると重くなる（揺れものの当たり判定） | ゲーム本体の揺れものは、粒ごとに全部のコライダーの位置と大きさを求め直すため、時間が「粒の数 × コライダーの数」で増える | 揺れもの1つの計算の最初に1回だけ求め、粒ごとにはその値を使う。結果は元と同じ（**ゲーム本体へのパッチ**） |
| 招待メニューの顔画像が、GPU と CPU の両方に数百MBずつ残る | ksPlug が一覧の顔画像を、カードの画像の大きさのまま・読み書きできる形で作る（471枚で GPU 486MB＋CPU 486MB、タイトルに戻っても残る） | 表示に足りる大きさで作り、CPU 側の写しを捨てる |
| VR のタイトル画面で、ksPlugVR のメニューがタイトルの UI に重なる所でクリックできない（レイが通り抜ける） | ゲーム本体の VRTK が、先に当たったキャンバスでレイを「当たった点・向き 0」に書き換えるため、後に調べる ksPlugVR のメニューに当たらない | ksPlugVR のメニューを調べるときだけ元のレイに戻す（VR のみ） |
| H 中に着替えるたびに古い服の画像が残り、H を出るまで解放されない（着替えを続けると VRAM が溢れることがある） | ゲーム本体（KKS）の不具合。H でキャラを読み込むと、着替えの後の掃除（`UnloadUnusedAssets`）を止めたまま戻さない。IllusionFixes も RAM に余裕があれば掃除を飛ばす | 前の着替えから5秒以上たってからの次の着替えと同時に、それまでの分をまとめて1回掃除する（0.5〜1.6秒止まる。**選択制**。無効にすると H を出たときに解放） |
| 通常版の H で、人数が多いほどフレームが遅くなる | ksPlug が H の間、毎フレーム H のアイテムと招待キャラをシーン全体から探す（女5人で約2.2ms/f） | 登録された対象だけを調べる。300フレームごとに元の検索と照合し、食い違えば覚え直す（通常版のみ） |
| 通常版の招待メニューを開いている間、フレームが遅くなる | ksPlug がカードごと・GUI のイベントごとに、ボタンの見た目（GUIStyle）を新しく作る | 見た目を1回だけ作って使い回す（通常版のみ） |
| ksPlugVR で H に入るたびに止まり、メモリが増える | ksPlugVR の衣装メニューが、H の開始のたびに全部の衣装カードを完全に読み、サムネイルを作り直す。古いサムネイルは破棄されない | 変わっていないカードは前回の項目を使い回し、新しい・変わったカードだけを読む。消えた・変わったカードのサムネイルは破棄する（VR のみ） |
| ksPlugVR のキャラメニューを開いたまま着替えると、毎フレーム例外が出て、H を出るまでメニューを閉じられない | キャラメニューが開いたときの背骨のボーンを持ち続け、骨を足すカードの着替えで骨が作り直されると、破棄されたボーンを読む | 破棄されていれば今の背骨に覚え直す（VR のみ） |
| H で人数が多いと GPU が重い（性能の設定） | 全キャラが影を落とす（影の描画） | H の間、招待キャラの投射影を止める（既定。All = 全キャラ、Keep = 止めない） |
| 通常版の H を放置していると、メモリが増え続ける（約600MB/分） | ksPlug の招待キャラが待機中に自分でモーション（ダンス・ストレッチなど）を変えるたび、モーションのコントローラー（ゲームの `ChaControl.LoadAnimation`、と ksPlug が直接読む経路）が読み直され、同じ内容のコピー（1回 約28MB）ができる。H の間は着替えの後の掃除が止まっているため、H を出るまで溜まる | H の間、読んだコントローラーを種類ごとに覚えて使い回す（H を出ると忘れる） |
| 体位を選ぶたびに招待キャラが浮き上がり、天井を超える（KKS_ClothCycler を入れているとき） | ksPlug は招待キャラの足場を「真下に探して最初に当たった当たり判定」で決める。ClothCycler が全キャラの体に付ける当たり判定 `ClothCyclerCollision`（トリガーではない）が足場になり、変更のたびに 0.4〜0.9m ずつ上がる | その名前を、ksPlug が足場にしない名前の一覧に足す（設定で変えられる） |
| 床の見た目に当たり判定が無いマップで、招待キャラが床に埋まる | ksPlug は当たり判定の無い床を素通りして、下の地面や ksPlug の床の板に置く | 設定のキーワードに合う床のメッシュに、同じ形の MeshCollider を付けた子を足す（既定: Project DIVA H-Map Collection の駅のホーム、バスの車内の床） |
| ksPlug で招待した男性キャラが、女性の声で話す | ksPlug は男性の招待キャラにも女性用の性格を割り当て、挨拶・キス・触られた時・脱衣・エッチ中などに声を鳴らす | 男性の招待キャラの声を消音し、口も動かさない（主役の女性・女性の招待キャラは変わらない。設定で戻せる）。0.17.4 から `SetLipSync(null)` を呼ばないので、`SetLipSync` にフックを当てる別のプラグイン（KKS_KeyboardShortcuts 0.1.08）の警告が出ない |
| `DisableGuestDynamicBones` を有効にすると、招待女性に KKS_BetterPenetration の変形が出ない | BP は女性の股間 `cf_J_Vagina`・お腹 `cf_J_Belly`・尻穴 `cf_j_ana` の揺れものを使うが、それも止めてしまう | この 3 つは止めない（設定 `[DynamicBonePerf] KeepBetterPenetrationBones`、既定は有効） |
| 主役の H に 3 人以上の招待キャラを JOIN させると、3 人目が 2 人目の位置に重なる | ksPlug が 2 人目の枠しか確かめず、3 人目以降を許してしまう | JOIN は 2 人まで（設定 `[MainJoin] LimitMainJoin`、既定は有効） |

実機での効果（通常版、ksPlug 1.7.0）:
- 絶頂ループは発生しなくなり、ksPlug 由来の例外は0件になりました（対策前は1回の H で数千件）。
- フリーH の招待メニューの準備で増える Mono は、+7.6GB から +77〜117MB になりました。準備の時間は約2.4秒です。
- 1フレームの時間（女性7人）は、回避策なしで 137ms（7fps）、回避策ありで 25ms（40fps）でした。揺れものの処理は人数によらず約2msになります。

0.10.2 で加えた回避策の効果（ksPlug 1.7.3 / ksPlugVR 1.7.3）:
- 揺れものの当たり判定（通常版、女性6人、招待キャラの揺れものも動かす）: 揺れものの処理 約24 → 約10ms/f、1フレーム 約43 → 約27ms。元の処理との比較 約226万回で、結果の違いは0でした。
- 招待メニューの顔画像（VR、471枚）: GPU 側 486MB → 212MB、CPU 側の写し 約486MB を解放。見た目の違いはありませんでした。
- H 中の着替えの掃除（VR・通常版）: 着替えを繰り返しても古い服の画像が積み上がらなくなりました。1回の掃除は VR で 0.6〜0.7秒、通常版で 0.5〜1.6秒です。

0.11.0〜0.13.0 で加えた回避策の効果（ksPlug / ksPlugVR 1.7.3）:
- H の全体検索（通常版）: 女性5人で `HCtrl.Update` 2.24 → 0.06ms/f、1フレーム 24.8 → 23.2ms（約 +7%）。女性10人で 3.04 → 0.07ms/f。元の検索との照合で食い違いは0でした。
- 招待メニューのボタン（通常版）: メニューを開いている間の `MenuInvite.OnGUI` 5.47 → 2.59ms/f。見た目の違いはありませんでした。
- 衣装メニュー（VR、134枚）: H に入るたびに 1,565ms → 初回 541ms、2回目から 5ms。
- キャラメニュー（VR）: 開いたまま着替えて出ていた例外 5,087件 → 0件。メニューは閉じられます。
- キャラの影（Invited）: GPU 約 −4.3ms/f（通常版 女性7人・VR 女性6人）。VR は 28 → 31fps。通常版は CPU が律速のため fps は変わりませんでした（GPU に余裕が増えます）。

0.14.0〜0.17.1 で加えた回避策の効果（ksPlug 1.7.3、通常版）:
- モーションのコントローラーの使い回し: H の放置で約600MB/分増えていたメモリが増えなくなりました（コントローラーの読み込み 275 回のうち、実際に読んだのは 4 回）。
- 足場（KKS_ClothCycler）: 体位を選んでも招待キャラが浮き上がらなくなりました。
- 床の当たり判定: 駅のホーム（PDHM076）とバスの車内（MHM_REAL_001）で、招待キャラが床に埋まらなくなりました。
- 男性の招待キャラの声: 消音されました（口も動きません）。

## 2. 導入方法

1. `ksPlugPatcher_NRE.dll` を `[ゲームのインストール先]\BepInEx\plugins\ksPlugPatcher_NRE\`（または任意のプラグインのフォルダ）にコピーします。
2. ゲームを起動します。

ksPlug が無い環境でも読み込めます。その場合、ゲーム本体への回避策（絶頂ループ、表情のリスト、揺れものの計算回数の上限）だけが働きます。

### 2.1. ソースからビルドする場合

本プロジェクトはゲーム本体と BepInEx の DLL を**相対パスで参照**します（`..\..\BepInEx\core\`、`..\..\KoikatsuSunshine_Data\Managed\`）。

1. `ksPlugPatcher_NRE` フォルダごと、**ゲームのインストール先の直下**に置きます。
2. そのフォルダで `build_and_deploy.ps1` を実行します（.NET SDK が必要です）。

`..\Deploy\ksPlugPatcher_NRE\` に出力されます。別の場所に置く場合は、`ksPlugPatcher_NRE.csproj` の `HintPath` と `GameManagedPath` を環境に合わせて書き換えてください。
ksPlug.dll は参照しません（ksPlug と ksPlugVR の型は、動作中のプロセスに合う方からリフレクションで取り出します）。

## 3. 設定項目（`BepInEx\config\kkttspj.kks.ksplugpatcher.nre.cfg`）

0.5.1 までの設定ファイル `com.your.kks.ksplugpatcher.nre.cfg` は、0.6.0 の初回の起動で新しい名前に引き継ぎます（古いファイルは残ります）。

| セクション | キー | 既定 | 内容 |
|---|---|---|---|
| ParentObjectCtrlStaleRefFix | EnableParentObjectCtrlStaleRefFix | true | 絶頂ループの回避策（ゲーム本体へのパッチ） |
| KsPlugStaleRefFix | EnableColDefsManagerStaleRefFix | true | ksPlug の ColDefsManager の例外の回避策 |
| KsPlugStaleRefFix | EnableBellyCtrlStaleRefFix | true | ksPlug の BellyCtrl の例外の回避策 |
| KsPlugStaleRefFix | EnableCtrlBonesStaleRefFix | true | ksPlug の CtrlBones・AI.IsCloseFromMBoy の例外の回避策 |
| LazyInviteCardList | EnableLazyInviteCardList | true | 招待メニューのカードの遅延読み込み。ストーリー中の H（セーブのヒロインの一覧）は対象外 |
| LazyInviteCardList | PartialLoad | true | 一覧のカードを部分読み込みで作る（無効にすると、1枚ずつ完全に読んでから軽量版にする） |
| LazyInviteCardList | ShrinkInviteMenuFaces | true | 招待メニューの顔画像を、表示に足りる大きさ（VR は 252x352 まで）の読み書き不可の画像にする（次に一覧を読むときから反映） |
| FaceListReloadOnSwap | EnableFaceListReloadOnSwap | true | 交代時に表情のリストも読み直す（交代のたびに約0.5秒の読み込みが増えます） |
| MaterialNullGuard | EnableMaterialNullGuard | true | 顔のマテリアルが無いキャラの例外の回避策（再起動で反映） |
| DynamicBonePerf | DisableGuestDynamicBones | true | 招待キャラの揺れもの（髪・服・アクセサリ）の計算を止める。止めた揺れものは初期の姿勢で静止します。メインのヒロインと男性は対象外。ゲーム中に切り替えられます |
| DynamicBonePerf | DisableGuestBreastDynamicBones | false | 上に招待キャラの胸など（DynamicBone_Ver02）も含める |
| DynamicBonePerf | LimitDynamicBoneIterations | true | すべてのキャラの揺れものの1フレームの計算回数を MaxIterationsPerFrame までに抑える。60fps 以上なら見た目は変わりません |
| DynamicBonePerf | MaxIterationsPerFrame | 1 | 上の上限（1〜2。3以上はゲーム本体と同じ） |
| DynamicBonePerf | EnablePerfDiagnostics | false | H の間、30秒ごとにフレーム時間・揺れものの数と処理時間などをログに出す（調査用） |
| DynamicBoneColliderCache | EnableColliderCache | true | 揺れものの当たり判定で、コライダーの位置と大きさを揺れもの1つにつき1回だけ求める（結果は元と同じ）。ゲーム中に切り替えられます |
| DynamicBoneColliderCache | MergeColliderLoop | true | 粒ごとのコライダーのループを1回の呼び出しにまとめる（EnableColliderCache が有効なとき） |
| DynamicBoneColliderCache | VerifyColliderCache | false | 元の処理でも計算して結果を比べ、違った回数を60秒ごとのログに出す（確かめる用。有効の間は重くなります） |
| HContextReset | EnableHContextResetOnTitle | true | タイトルに戻ったとき、ksPlug の H の状態が残っていれば戻す（通常版の ksPlug のみ） |
| HContextReset | EnableEndHGuard | true | ksPlug の H の終わりの処理が前の H の残りで例外になるときの保険 |
| HoushiVoiceWaitFix | EnableSpeedUpVoiceWaitFix | true | 奉仕で、速さのパッドのクリックで立った voiceWait を、H が既に進んでいれば戻す（ゲーム本体へのパッチ、通常版のみ） |
| HoushiVoiceWaitFix | EnableVoiceWaitWatchdog | true | 奉仕のループ中・射精を選ぶ前に、待つ声もクリックも無いのに voiceWait が WatchdogSeconds 続いたら戻す（保険） |
| HoushiVoiceWaitFix | WatchdogSeconds | 3 | 上の秒数 |
| HStallDiag | EnableHStallDiagnostics | false | H の操作（クリック）・voiceWait の変化と、絶頂の前後で StallSeconds 以上とどまったときの状態（声・ボタン・マウスの下の UI など）をログに出す（調査用。ログが多くなります） |
| HStallDiag | StallSeconds | 15 | 上の秒数 |
| HOutfitCleanup | EnableHOutfitCleanup | true | H 中の着替えで出た古い服の画像をまとめて掃除する（掃除の間 0.5〜1.6秒止まります。気になる場合は false。H を出れば解放されます） |
| HOutfitCleanup | Timing | WithNextChange | 掃除する時期。WithNextChange: 前の着替えから DelaySeconds 以上たってからの次の着替えと同時（最後の着替えの分は、次の着替えか H を出るまで残る）。AfterDelay: 最後の着替えから DelaySeconds 後（着替えの後に別に一瞬止まる） |
| HOutfitCleanup | DelaySeconds | 5 | 上の秒数（1〜60） |
| HOutfitCleanup | IdleFallbackSeconds | 0 | WithNextChange のとき、着替えが無いままこの秒数たったら残りを掃除する（0 で無効） |
| HOutfitCleanup | BypassIllusionFixesMemoryCheck | true | IllusionFixes が入っているとき、その「RAM に余裕があれば掃除を飛ばす」判定を通さずに掃除する（IllusionFixes は VRAM を見ないため） |
| KsPlugSearchCache | CacheHItemCheck | true | H のアイテムが無いときの毎フレームの全体検索を省く（アイテムがあるときのクリック判定は元の処理。通常版のみ、ゲーム中に切り替え可） |
| KsPlugSearchCache | CacheGuestKissCheck | true | 招待キャラのキスの判定を、登録した対象から調べる（通常版のみ、ゲーム中に切り替え可） |
| KsPlugSearchCache | VerifyIntervalFrames | 300 | 元の全体検索で照合する間隔（0 は初回・シーン読み込み後・設定変更後だけ）。食い違えば警告を出して覚え直す |
| InviteMenuGUI | CacheCardButtonStyle | true | 招待メニューのカードのボタンの見た目を使い回す（通常版のみ） |
| KsPlugStaleRefFix | EnableVRCharaMenuStaleRefFix | true | ksPlugVR のキャラメニューの例外の回避策（VR のみ、ゲーム中に切り替え可） |
| VRCoordinateList | CacheVRCoordinateList | true | ksPlugVR の衣装メニューの一覧を使い回す（VR のみ。無効のときは元の処理の所要時間をログに出す。次に一覧を作るときから反映） |
| CharacterShadows | CharacterShadowsVR | Invited | VR の H の間、キャラの投射影を止める。Invited = 招待キャラだけ（メインのキャラと男性の影は残す）、All = 全キャラ、Keep = 元のまま。H を出ると戻す。ゲーム中に切り替え可 |
| CharacterShadows | CharacterShadowsDesktop | Invited | 通常版の H の間、同じく |
| CharaLoadGCClearDiag | EnableCharaLoadGCClearDiagnostics | false | H 中の着替えで掃除が動かない原因を調べるログ（調査用） |
| VRMenuRaycast | FixRayForKsPlugMenus | true | VR のタイトルなどで、ksPlugVR のメニューがタイトルの UI に重なる所でクリックできない問題の回避策（VR のみ） |
| VRMenuRaycast | PreferKsPlugMenu | Off | レイが ksPlugVR のメニューに当たっているとき、その要素を先頭に並べ替える（WhenNearer: 手前のときだけ / Always: 常に）。通常は不要です |
| VRMenuRaycast | LogRaycastHits | false | レイの当たり先の上位4つをログに出す（調査用、VR のみ） |
| AnimatorControllerCache | EnableInH | true | H の間、モーションのコントローラーを種類ごとに覚えて使い回す。ゲーム中に切り替えられます（切ると、その時点で忘れます） |
| GuestFootingFilter | ExtraColliderFilters | ClothCyclerCollision | ksPlug が招待キャラの足場にしない当たり判定の名前（カンマ区切り。名前に含まれれば外す）。空にすると何もしません |
| MapFloorColliders | FloorMeshKeywords | station_home,BM0070101_0 | 当たり判定を足す床のメッシュの名前のキーワード（カンマ区切り）。空にすると何もしません。読み込まれているマップに付け直します |
| GuestBoyVoice | MuteGuestBoyVoices | true | ksPlug で招待した男性キャラの声を消音する（口も動かさない）。false にすると ksPlug のまま話します |
| DynamicBonePerf | KeepBetterPenetrationBones | true | `DisableGuestDynamicBones` が有効なとき、BetterPenetration が使う招待キャラの揺れもの（`cf_J_Vagina`・`cf_J_Belly`・`cf_j_ana`）は止めない。ゲーム中に切り替えられます |
| MainJoin | LimitMainJoin | true | 主役の H への招待キャラの JOIN を 2 人までにする。ゲーム中に切り替えられます |

設定を変更すると、ログに `[設定] … を 前 → 後 に変更しました` が出ます。

## 4. ログ

起動時に、回避策ごとに `… に回避策を適用しました` が出ます。ksPlug の版が違うなどで対象が見つからない場合は、その回避策だけが無効になり、Warning で理由が出ます。
回避策が働いたときの例:

```
[ParentObjectCtrlFix][ProcObi] … で、破棄済み・未登録の小物 7件を飛ばしました（anim=Insert）。
[ksPlugStaleRefFix][BellyCtrl] chaF_007 の破棄されたお腹のボーン … を探し直しました。
[LazyInviteCards] 招待メニューのカード 375枚を軽量版にしました（部分読み込み 375枚 / …）。所要 2365ms、Mono 使用 663→740MB。…
[LazyInviteCards] 招待のためカードを読み直しました: 名前 (パス)
[FaceListReload] 枠0: 表情リストを c21 → c08 に読み直しました（1回目、1457件、544ms）。
[MaterialNullGuard] FaceExpr.SetExpression: 名前 のマテリアルが無いため SetColor(_overcolor2) を飛ばしました（このキャラ・この所で 1回目）。
[HContextReset] タイトルに戻ったとき ksPlug の H の状態が H のまま残っていたため、Default に戻しました（ksPlug の H の制御 1個を破棄、招待キャラ 11人は ksPlug が H の終わりと同じく破棄します）。
[HoushiVoiceWait] 速さのパッドのクリックで voiceWait が立ちましたが、H は既に WLoop に進んでいるため戻しました（…）。
[DynamicBoneColliderCache] 直近 60秒: 前計算 137727回・前計算の値で当たり判定 9927349組（165203組/秒）・元の処理で当たり判定 0組・まとめたループ 436033回 / …
[LazyInviteCards] 招待メニューのカード 471枚を軽量版にしました（…）。… 顔画像: 縮小 67枚・CPU 側の写しだけ捨てた 404枚 / GPU 側の見積 486MB → 212MB、CPU 側の写し 約486MB を解放。
[HOutfitCleanup] H 中の着替え 1回の分を、次の着替えと同時に（前の着替えから 10秒）、使っていない画像の掃除をIllusionFixes の RAM の判定を通さずに行いました（…、累計 1回）。…
[SearchCache] 前回のシーン読み込みから: HItem 呼出 28072 / 全体検索 96 / 食い違い 0; AIGuest 呼出 28072 / 全体検索 96 / 食い違い 0（…）
[CoordListCache] 衣装一覧: 134件（使い回し 134・読んだ 0・衣装カードでない 0・破棄 0）5ms
[ksPlugStaleRefFix][MChara] chaF_003 のキャラメニューの基準の骨を覚え直しました（待ったフレーム 0。frame 4200）。
[CharacterShadows] Invited: 対象のキャラ 5人・止めている Renderer 323個（うち影だけの Renderer 5個）。今回 止めた 323・戻した 0・…
```

## 5. 既知の制約

- VR（ksPlugVR 1.7.3）では、パッチの適用・招待の一覧の遅延読み込み、H の中の揺れものの当たり判定・着替えの掃除・顔画像の縮小、タイトルのメニュー・キャラメニュー・衣装メニュー・キャラの影の回避策を確認しています。
- 着替えの掃除（`HOutfitCleanup`）は、掃除の間 0.5〜1.6秒止まります（読み込まれている物の数で決まり、解放する量にはよりません）。既定の時期では着替えの停止に続けて止まるので目立ちにくくなりますが、最後の着替えの分は次の着替えか H を出るまで残ります。KK のゲームは着替えのたびに同じだけ止まっています。
- VR の H には `HSceneProc` が無いため、`EnablePerfDiagnostics`（調査用の計測）のログは VR では出ません。回避策は VR でも働きます。
- 招待キャラの揺れものを止めると、招待キャラの髪・スカートなどは静止します（体の揺れは残ります）。気になる場合は `DisableGuestDynamicBones` を false にしてください（`LimitDynamicBoneIterations` だけでも、7人で 137ms → 42ms 程度に軽くなります）。
- 遅延読み込みで、一覧のカードは ChaFile の読み込みを通らないため、他のプラグインの読み込みの処理（Sideloader の「見つからない MOD」の警告など）は一覧のカードでは走りません。招待したカードは完全に読み直すので、そのキャラには通常どおり走ります。
- 顔のマテリアルの回避策は、顔のマテリアルが無いキャラ（KK から変換した頭の MOD のカードなど3人）で、表情とアヘ顔の処理の例外が0件になることを確認しています。
- キャラの影を止めると、招待キャラの影（地面や他のキャラに落ちる影）が消えます。前後を直接比べなければ気付きにくい程度ですが、気になる場合は `CharacterShadowsVR` / `CharacterShadowsDesktop` を Keep にしてください。BepInEx は既にある設定ファイルの値を変えないので、0.13.0 より前の開発版で Keep にしていた場合はそのまま残ります。
- 衣装メニューの使い回し（VR）で、一覧の項目の衣装データは空です（一覧の外では使われず、着せるときは ksPlugVR がファイルから読み直します）。中身のデータだけが壊れたカードは、元の処理では一覧から外れますが、使い回しでは一覧に出ます（選んでも ksPlugVR の読み込みで失敗し、何も起きません）。
- 3P の奉仕では、「出すよ」を押した後、2人の声が終わるまで先に進まず、その間は H のボタンが押せません（ゲーム本体の作り。不具合ではありません）。声を差し替える MOD で声が長いと、その分だけ長く待ちます。
  なお、KKS の奉仕は、興奮ゲージが 100% になっても「出すよ」を押すまで射精に進みません（これもゲーム本体の作り）。
- タイトルに戻ったときの回避策は、通常版の ksPlug 1.7.3 で確認しています（招待キャラ 11人は5秒後には残っておらず、片付くまでの数フレームに ksPlug の例外が数件出るだけ）。奉仕の voiceWait の回避策は、パッドのクリックで立った voiceWait を戻す動作を実機で確認しています。保険（WatchdogSeconds）が働いた記録はまだありません。
- モーションのコントローラーの使い回し（0.14.0〜）で、覚えた分（種類ごとに1つ）は H の間残ります。H を出ると忘れます。
- 足場の対策（0.15.0〜）は、KKS_ClothCycler を入れていなければ何も変わりません。まれに、場所の変更の直後に1人だけ、ゲームの愛撫の当たり判定（`aibu_hit_head`）が足場になることがあります（次の体位の変更で直ります）。気になる場合は `ExtraColliderFilters` に `aibu_hit` を足してください。
- 床の当たり判定の既定のキーワードは、上の2つのマップ用です。ほかのマップで招待キャラが床に埋まる場合は、`FloorMeshKeywords` にその床のメッシュの名前（の一部）を足してください。
- 男性の招待キャラの声は、再生は止めず mute にしています（ksPlug の表情の処理が、声が無いと毎フレーム出し直すため）。声を差し替える MOD も、この男性の声は鳴りません。
- Material Editor のテクスチャが H を出た後も残る問題は、本プラグインではなく、別のプラグイン KKS_METextureLeakFix で回避します（Material Editor 5.0 以降は Material Editor 自身で解決しています）。

## 6. 更新履歴

- 0.17.5: 主役の H への JOIN を 2 人までにしました（`MainJoinLimit`）。3 人目が 2 人目と同じ位置に重なっていました。
- 0.17.4: 男性の招待キャラの消音で `SetLipSync(null)` を呼ばないようにしました（`SetLipSync` にフックを当てる別のプラグインが、null で例外を出して警告を出していました）。
- 0.17.3: `DisableGuestDynamicBones` が有効でも、BetterPenetration が使う揺れもの（股間・お腹・尻穴）は止めないようにしました（`KeepBetterPenetrationBones`）。0.17.2 は内部の診断の変更で、公開していません。
- 0.17.1: 男性の招待キャラの声の消音（0.17.0）の確認用のログの設定を廃止しました。
- 0.17.0: ksPlug で招待した男性キャラが女性の声で話す問題の回避策を加えました（`GuestBoyVoiceMute`、既定は有効）。
- 0.16.0: 床の見た目に当たり判定が無いマップで招待キャラが床に埋まる問題の回避策を加えました（`MapFloorColliders`）。0.16.1〜0.16.12 は公開していません（0.16.0 と機能は同じです）。
- 0.15.0: KKS_ClothCycler を入れていると、体位を選ぶたびに招待キャラが浮き上がる問題の回避策を加えました（`GuestFootingFilter`）。
- 0.14.1: ksPlug が直接読むモーションのコントローラー（主の女性のダンスなど）も使い回すようにしました。
- 0.14.0: H の放置でメモリが増え続ける問題の回避策を加えました（`AnimatorControllerCache`）。
- 0.13.0: 通常版の H の毎フレームの全体検索を減らしました（`KsPlugSearchCache`）。招待メニューのボタンの見た目を使い回すようにしました（`InviteMenuGUI`）。ksPlugVR の衣装メニューの一覧を使い回すようにしました（`VRCoordinateList`）。ksPlugVR のキャラメニューを開いたまま着替えると閉じられなくなる問題の回避策を加えました。H の間、招待キャラの投射影を止める設定を加えました（`CharacterShadows`、既定 Invited）。作者向けの文書に #14〜#17 を加えました。（0.11.0〜0.12.0 は公開していない開発中の版です。）
- 0.10.2: 揺れものの当たり判定を、結果を変えずに軽くしました（`DynamicBoneColliderCache`）。招待メニューの顔画像を表示に足りる大きさにして、CPU 側の写しを捨てるようにしました（`ShrinkInviteMenuFaces`）。VR のタイトルで ksPlugVR のメニューがクリックできない問題の回避策（`VRMenuRaycast`）と、H 中の着替えで古い服の画像が残るゲーム本体の不具合の回避策（`HOutfitCleanup`、選択制）を加えました。作者向けの文書に §6 の追記と §12・§13 を加えました。（0.8.0〜0.10.1 は公開していない開発中の版です。）
- 0.7.1: H の途中で設定画面の「タイトルへ」を使うと、招待キャラが残り、次の H を終えられなくなる問題の回避策を加えました。奉仕で H のボタンが押せなくなるゲーム本体の不具合の回避策を加えました。調査用のログ（`HStallDiag`、既定は無効）を加えました。作者向けの文書に §10・§11 を加えました。
- 0.6.0: GitHub での公開に合わせて、GUID を `kkttspj.kks.ksplugpatcher.nre` に変えました（設定ファイルは初回の起動で引き継ぎます）。ライセンスを MIT にしました。ksPlug の作者向けの文書 `docs/KSPLUG_ISSUES.md` を加えました。ksPlug・ksPlugVR 1.7.3 での動作を確認しました。
- 0.5.1: ksPlugVR 1.7.2 で、遅延読み込みのまとめのログ（`[LazyInviteCards] 招待メニューのカード N枚を軽量版にしました …`）が出なかったのを直しました。ksPlugVR 1.7.2 は招待の一覧を H のキャラ選択の時点（`MenuInvite.InitFileList`）で読むため、ログもその時点で出ます。遅延読み込み自体は 0.5.0 でも働いていました。
- 0.5.0: 最初のリリース（ZIP での仮リリース）。

## 7. ライセンス・免責

- **MIT ライセンス**です（[LICENSE](LICENSE)）。本プラグインは、ksPlug の作者の負担を減らすため、見つかった不具合を実際に直す形で示すものです。ksPlug の作者は、コードや文書のどの部分も自由に ksPlug に取り込めます。
- **本ソフトは無保証で提供されます。** 利用によって生じたいかなる損害（セーブデータの破損、ゲームの不具合、他プラグインとの競合などを含む）についても、作者は責任を負いません。自己責任でご利用ください。
- **ksPlug は別の作者による著作物であり、本リポジトリ・配布物には含まれていません。** 本プラグインは ksPlug とゲーム本体の不具合を外から回避するためのパッチであり、ksPlug 本体を配布・改変するものではありません。ksPlug 本体は配布元から入手してください。ゲーム本体・BepInEx・その他のプラグインのファイルも同梱していません。
- 本プラグインは ksPlug とゲーム本体の動作を実行時に書き換えます。**ksPlug やゲームのバージョンが変わると対象のメソッドが見つからず、機能の一部または全部が無効になることがあります**（その場合はログに理由が出ます）。

---
作成日時: 2026年10月1日 / 最終更新: 2026年12月6日 (v0.17.5)
作成者: Claude Opus 5.5
