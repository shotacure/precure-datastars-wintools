using System.Text.RegularExpressions;

namespace PrecureDataStars.SiteBuilder.Utilities;

/// <summary>
/// 声の役の名前が、ふつうの言葉の役（名前の無い役：「女性」「街の人々」「生徒」「漁師」「パトロール隊員G」「テディベアをもらった少女」）かを見分ける。
/// 人物の題の括弧と説明文で、名前のある役を名前の無い役より先に選ぶために使う（<c>PersonsGenerator.TopVoiceRole</c>）。
/// 個別ページのあるキャラクターの役は、ここを通さずに名前のある役とする（作品の中の種族・手下の名前〔スナッキー・ヤミクラゲなど〕を含む）。
/// <list type="number">
///   <item><description>後ろの見分けの印（A・B・1・①・括弧書きの所属）を外し、空白で区切った名前は後ろの語で見る（「まんじゅう屋 店主」「先輩モデル にこるん」）</description></item>
///   <item><description>ふつうの言葉（<see cref="Words"/>）で終わるなら名前の無い役（「理科の先生」「ドーナツ屋の店長」は 3 の側で見る）</description></item>
///   <item><description>肩書き・敬称（<see cref="Titles"/>）で終わるときは、前が空・「の」「屋」「部」「店」で終わる・ふつうの修飾（担任・理科など）・ふつうの言葉のときだけ名前の無い役
///     （「高木先生」「深澤監督」「上田アナウンサー」は名前のある役）</description></item>
///   <item><description>1 字の言葉（<see cref="ShortWords"/>）で終わるときは、前が空・「の」で終わる・2 字以下・ふつうの言葉のときだけ名前の無い役（「益子道男」は名前のある役）</description></item>
///   <item><description>「お」＋1 字（「お亀」「お鶴」）と「ニコ」で始まるニコガーデンの動物（「ニコカエル」）は名前のある役</description></item>
/// </list>
/// </summary>
public static class GenericRoleName
{
    private static readonly string[] Words = Split(@"
人々 人たち 人びと 住人 住民 住民たち 市民 国民 村人 大人 群衆 観客 観衆 乗客 通行人 野次馬 外国人 大道芸人
女性 男性 少女 少年 女の子 男の子 子ども 子供 こども 幼児 園児 赤ちゃん 赤ん坊 青年 若者 老人 老婆 老女 婦人 老婦人 男の人 女の人
生徒 女生徒 男生徒 学生 女学生 女子学生 高校生 中学生 小学生 大学生 女子高生 男子高校生 女子高校生 同級生 下級生 上級生 受験生 新入生 卒業生 練習生 クラスメイト 友達 友だち 仲間 後輩 不良
女子 男子 志望の子
母親 父親 お母さん お父さん 祖母 祖父 家族 両親 おばあさん おじいさん おばあちゃん おじいちゃん おばちゃん おじちゃん おばさん おじさん お兄さん お姉さん おにいさん おねえさん おっちゃん オヤジ おやじ オッサン 主婦 奥さん 夫人 主人 老主人
店員 店主 客 お客 お客さん 部員 委員 会員 隊員 団員 係員 職員 社員 従業員 作業員 宅配員 駅員 警備員 消防隊員 スタッフ アルバイト バイト 業者
アナウンス 司会 司会者 リポーター レポーター ナレーター コメンテーター ディレクター アシスタントディレクター プロデューサー AD MC OL カメラマン ヘアメイク アシスタント
助監督 演出家 照明係 案内係 受付 会計 書記 編集長 編集者 記者 漫画家 作家 画家 配信者
警察官 警官 刑事 警部 警備隊 調査隊 衛兵 兵士 兵隊 車掌 運転手 司書 保育士 審査員 審判 主審 アンパイア 歯医者 医者 医師 看護師 看護士 看護婦 婦長 理学療法士 指導医
漁師 農家 パティシエ シェフ コック ウェイター ウエイター ウェイトレス 売り子 配達員 郵便屋 大工 職人 教師 講師 コーチ トレーナー キャプテン 主将 リーダー ボス モデル 歌手 アイドル
ファン 観光客 選手 執事 老執事 秘書 秘書官 室長 研究員 科学者 魔法使い 魔女 マスター オーナー 支配人 大家 大臣 議長 理事長 識者 同僚 上司 監視役 飼い主 飼育員 養蜂家 館主
ガードマン ボディーガード ボランティア ライフセーバー サラリーマン バスガイド セレブ ピエロ 手品師 曲芸師 出演者 候補 応援団 サンタ サンタクロース
妖精 精霊 部下 子分 手下 魔物 魔人 モンスター 怪物 怪獣 宇宙人 星人 巨人 人魚 ロボット 人形 ぬいぐるみ テディベア マトリョーシカ ゾンビアイドル
動物 小鳥 ウサギ 子ウサギ クマ 子グマ 子熊 ネズミ ハリネズミ カラス スズメ ハト インコ ネコ クロネコ ミケネコ ボス猫 イヌ 子犬 サル キツネ タヌキ 小タヌキ ゾウ 子ゾウ 母ゾウ ヤギ 子ヤギ
イルカ ウシ オオカミ カエル カピバラ キジ シカ ダチョウ トラ ホワイトタイガー ハムスター フェネック ライオン ペガサス ヒナ ゴーレム 骸骨 般若 ろくろ首 お化け 雪の怪物 遊覧鳥 鳥民
強盗 泥棒 電話の声 ラジオの声 鏡の声 放送 校内放送 竜族 族 の長 屋 校長 教頭 幹部 門番 護衛 護衛隊 町娘 サムライ 領主 伝説のプリキュア 現場監督 舞台監督");

    private static readonly string[] Titles = Split(@"
先生 先輩 さん くん 君 ちゃん 様 さま パパ ママ 母 父 兄 姉 弟 妹 妻 夫 娘 息子 孫
会長 副会長 委員長 大会委員長 監督 マネージャー 隊長 王子 王子隊 王女 王女様 女王 国王 王様 王妃 貴婦人 姫 社長 部長 町長 村長 市長 署長 院長 館長 園長 団長 店長 長老 博士 教授 伯爵 番長 大番長 アナウンサー キャスター メイド");

    private static readonly string[] ShortWords = Split("男 女 人 民 鬼 亀 狼 兵 犬 猫");

    private static readonly HashSet<string> Modifiers = new(Split(@"
担任 副担任 理科 英語 国語 数学 社会 音楽 体育 美術 保健 家庭科 新任 教育実習 校医 副 大会 舞台 現場 助 町内 学級 規律 応援 図書館 老 大 前 元 新 女 男 若 お天気 ニュース TV"), StringComparer.Ordinal);

    private static readonly HashSet<string> WordSet = new(Words, StringComparer.Ordinal);

    private static readonly Regex Mark = new(@"(\s*[（(][^）)]*[）)])$|[A-Za-zＡ-Ｚａ-ｚ0-9０-９①-⑳ⅠⅡⅢⅣⅤ]+$", RegexOptions.Compiled);

    private static string[] Split(string text)
        => text.Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .OrderByDescending(x => x.Length).ToArray();

    /// <summary>役の名前が名前の無い役（ふつうの言葉の役）なら true。「A / B」の形は、どれかが名前のある役なら false。</summary>
    public static bool IsGeneric(string roleName)
        => roleName.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(IsGenericOne);

    private static bool IsGenericOne(string name)
    {
        string s = name.Trim();
        for (string prev = ""; prev != s;)
        {
            prev = s;
            s = Mark.Replace(s, "").Trim();
        }
        if (s.Length == 0) s = name.Trim();
        var parts = s.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0) s = parts[^1];
        if (s.Length == 0) return false;

        if (s.Length == 2 && s[0] == 'お' && !WordSet.Contains(s)) return false;
        if (s.StartsWith("ニコ", StringComparison.Ordinal) && s.Length > 2 && !WordSet.Contains(s)) return false;

        foreach (var t in Titles)
        {
            if (s == t) return true;
            if (!s.EndsWith(t, StringComparison.Ordinal)) continue;
            // 「〇〇の長」のように、肩書きより長いふつうの言葉にも当たるときは、言葉の側で見る。
            if (Words.Any(w => w.Length > t.Length && s.EndsWith(w, StringComparison.Ordinal))) break;
            return IsGenericPrefix(s[..^t.Length]);
        }
        if (Words.Any(w => s.EndsWith(w, StringComparison.Ordinal))) return true;
        foreach (var t in ShortWords)
        {
            if (!s.EndsWith(t, StringComparison.Ordinal)) continue;
            string pre = s[..^t.Length];
            return pre.Length <= 2 || pre.EndsWith('の') || IsGenericPrefix(pre);
        }
        return false;
    }

    private static bool IsGenericPrefix(string pre)
        => pre.Length == 0 || pre.EndsWith('の') || pre.EndsWith('屋') || pre.EndsWith('部') || pre.EndsWith('店')
            || Modifiers.Contains(pre) || IsGenericOne(pre);
}
