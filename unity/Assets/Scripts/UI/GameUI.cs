using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Shakutori
{
    /// <summary>UI Toolkit の画面（タイトル・HUD・地図・図鑑・メニュー・タッチ操作）。</summary>
    [RequireComponent(typeof(UIDocument))]
    public class GameUI : MonoBehaviour
    {
        static readonly Unity.Profiling.ProfilerMarker s_Hud = new Unity.Profiling.ProfilerMarker("Shaku.Hud");
        public Font bodyFont;
        public Font titleFont;

        public event Action ContinuePressed;
        /// <summary>タイトルの「しゃくとりの森」の文字をタップした（ひみつの操作）。</summary>
        public event Action LogoTapped;
        public event Action NewGamePressed;
        /// <summary>はじめから：練習してから はじめる（チュートリアル）。</summary>
        public event Action TutorialPressed;
        /// <summary>メニューの「チュートリアルをおわって、森へ」。</summary>
        public event Action TutorialEndPressed;
        public event Action ResumePressed;
        public event Action ToTitlePressed;
        public event Action ResetPressed;
        public event Action<int> QualityChanged;
        public event Action OverlayChanged;
        public event Action<string> TravelRequested;   // 地図からエリア移動
        public event Action<string> SkinSelected;
        public event Action<int> FastTravelRequested;    // 地図から名所へ
        public event Action<int> LandmarkTravelRequested;   // 図鑑から、すみかのそばの名所へ（ほかのエリアでも）
        /// <summary>おまかせ歩き：その場所（と、着いたとする半径）まで歩いて行く。</summary>
        public event Action<Vector3, float> WalkToRequested;
        /// <summary>タッチで地面をタップした（画面の座標）。そこまで歩いて行く。</summary>
        public event Action<Vector2> WalkToScreenPoint;
        LandmarkDef _walkAsk;
        float _walkAskAt = -99f;
        bool _tapPending;
        /// <summary>エリアの地図の絵（地図の下のボタンで、ほかのエリアの地図に切りかえるときに使う）。</summary>
        public Func<AreaLayout, Texture2D> MapProvider;
        public event Action RescueRequested;             // 動けなくなったら
        public event Action SaveRequested;               // いますぐセーブ
        public event Action PhotoRequested;              // 写真モードの切りかえ
        public event Action ExportSaveRequested;         // きろく：記録をファイルに書き出す
        public event Action ImportSaveRequested;         // きろく：記録をファイルから読みこむ
        public event Action PhotoShotRequested;          // 写真モード：とる
        public event Action PhotoFilterRequested;        // 写真モード：いろ（フィルター）をかえる
        public event Action PhotoWormRequested;          // 写真モード：しゃくとりむしをかくす・出す

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern float ShakuSafeInset(int side);
        [DllImport("__Internal")] static extern float ShakuCssSize(int axis);
#endif

        VisualElement _root, _hud, _look, _loading, _loadingFill, _title, _fade;
        VisualElement _mapOverlay, _pauseOverlay, _howtoOverlay, _confirmOverlay, _completeOverlay, _collectionOverlay;
        VisualElement _banner, _toasts, _prompt, _help, _touch, _joystick, _knob, _moveZone;
        VisualElement _tutorial, _tutorialCard, _tutorialOverlay, _tutorialKeys, _tutorialProgress, _tutorialProgressFill, _tutorialGuide, _tutorialMark;
        Label _tutorialStep, _tutorialTitle, _tutorialText, _tutorialNote, _tutorialMarkLabel, _tutorialArrow;
        VisualElement _tutorialHint;
        float _hintPulseAt;
        Label _wormZzz;
        VisualElement _minimapMask, _minimapImage, _minimapPlayer, _bigmap, _bigmapPlayer, _mapAreas;
        VisualElement _creatureCard, _creatureCardImg, _zukanImg, _skinGrid, _recordList;
        Label _dropCount, _placeCount, _creatureCount, _dropLabel, _areaTitle, _areaName;
        Label _bannerSub, _bannerTitle, _bannerDesc, _promptKey, _promptText, _helpHint, _rotateHint;
        Label _mapTitle, _mapSummary, _confirmText, _completeTitle, _completeText;
        Label _creatureCardName, _creatureCardDesc, _zukanName, _zukanArea, _zukanDesc;
        VisualElement _zukanHabitat, _zukanGo, _zukanFriend;
        Label _zukanHabitatTitle;
        ScrollView _zukanDetail;
        Texture2D _mapTexture;
        ScrollView _legend, _zukanGrid;
        Button _continue, _qLow, _qHigh, _tNormal, _tLarge;
        Slider _sens, _music, _sfx, _ambience, _fov, _master, _bright;
        Toggle _invertZoom, _leftHand, _tapToWalk, _captions, _pauseBlur, _longNotice;
        bool _pauseFromTitle;   // タイトルの「せってい」から開いたメニュー（設定だけを見せる）
        Label _caption;          // いきものの声の字幕
        float _sfxPreviewAt = -9f;
        float _touchActiveAt;
        string _modesCache = "";
        int _modesKey = -1;
        VisualElement _photoBar;
        Label _modes;
        /// <summary>おまかせ歩きの途中か（GameManager が毎フレーム入れる。画面に印を出す）。</summary>
        public bool AutoWalking { get; set; }
        /// <summary>おまかせ歩きの行き先（地図に印）。</summary>
        public Vector3? AutoWalkTarget { get; set; }

        /// <summary>「あたらしくなったこと」の版（ふえたら、タイトルで一度だけ見せる）。</summary>
        public const int NewsVersion = 2;
        public const string NewsText =
            "・平らな所で糸のボタン（Space）を押すと、ぴょんと跳べます。長押しでためると、もっと高く\n" +
            "・壁へ跳ぶと、しがみつく。キノコの上で弾む瞬間に押していると、もっと高く弾む\n" +
            "・押したらすぐ歩きだし、頭が先に行きたい方を向く。歩いている途中でも曲がれる\n" +
            "・がけのふちで落ちかけても、糸のボタンでぶら下がれる\n" +
            "・しゃくとりむしと、いきものたちのすがたを作りなおし。首としっぽが、なめらかに動く\n" +
            "・木の年輪、松の葉、貝がら、プレゼントなど、すべてのエリアの物をきれいに";

        /// <summary>タイトルで、まだ見ていなければ「あたらしくなったこと」を一度だけ見せる。見せたら true。</summary>
        public bool ShowNewsOnce()
        {
            if (Application.isBatchMode || !SaveSystem.HasSave || SaveSystem.Settings.newsSeen >= NewsVersion) return false;
            SaveSystem.Settings.newsSeen = NewsVersion;
            SaveSystem.SaveSettingsSoon();
            ShowComplete(true, "あたらしくなったこと", NewsText);
            return true;
        }
        float _captionUntil;
        /// <summary>カメラの距離を、はじめにもどしてほしい（設定のボタン）。</summary>
        public event Action CameraResetRequested;
        /// <summary>設定を変えた（明るさなど、ゲームの方で入れなおすもの）。</summary>
        public event Action SettingsApplied;
        Toggle _invert, _invertX, _autoCam, _minimapRot, _autosave, _motion, _vibrate, _observe;
        VisualElement _reticle, _saveIndicator, _minimapNorth;
        Label _reticleText, _creatureCardSub, _silkLabel, _silkTop;
        VisualElement _silkButton;
        float _saveShowUntil;
        Action _confirmAction;
        VisualElement _creditsOverlay, _photoHint, _bigmapHere;
        Label _titleProgress, _version, _loadingTip, _pauseSummary;
        Toggle _sprintToggle, _aimToggle, _helpToggle, _wallUpToggle;
        readonly Queue<(string sub, string title, string desc)> _bannerQueue = new Queue<(string, string, string)>();
        readonly List<VisualElement> _miniCreatures = new List<VisualElement>();
        readonly List<Vector3> _nearCreatures = new List<Vector3>();
        float _bannerShownAt, _cardShownAt;
        int _cardExtra;
        string _continueBase = "つづきから";
        string _zukanFilter = "";
        bool _photoMode;
        float _lastTapTime = -9f;
        Vector2 _lastTapPos;
        readonly Dictionary<int, (Vector2 pos, float time)> _tapStart = new Dictionary<int, (Vector2, float)>();
        float _tipTimer, _safeTimer;
        int _tipIndex;
        Vector4 _safeInsets = new Vector4(-1f, -1f, -1f, -1f);

        /// <summary>読み込み画面に出すひとことヒント。</summary>
        public static readonly string[] Tips =
        {
            "壁を登っているときに糸ボタンを押すと、はなれて落ちられます。",
            "平らな所で糸ボタンを押すと、ぴょんと跳べます。長押しでためると、もっと高く遠くへ。",
            "キノコのかさの上に跳びのって、弾む瞬間に糸ボタンを押していると、もっと高く弾めます。",
            "壁へ向かって跳ぶと、そのまましがみついて登れます。",
            "高いところで糸を出すと、ぶら下がってゆっくりおりられます。",
            "「ねらう」で好きな場所に糸を飛ばして、たぐり寄せられます。",
            "背伸び中にスティックをたおすと、上半身だけで見まわせます。",
            "スティックを少しだけたおすと、ゆっくり進みます。",
            "見つけた名所へは、地図の名所の「ここへ」で、すぐ移動できます。前に行った場所の名所へも行けます。",
            "地図の下のボタンで、前に行った場所の地図も見られます。",
            "動けなくなったら、メニューの「動けなくなったら」で安全な場所へもどれます。",
            "トンネルやとびらをくぐると、となりの場所へ行けます。行った先にも、まだ先へつづく道があるかも。",
            "しずくは、登った先や、葉っぱやベンチの下のかげにもかくれています。",
            "しずく・名所・いきもの・観察したしぐさの数で、きせかえがふえていきます。",
            "いきものに近づくと、図鑑に登録されます。",
            "見つけたいきものに、しずかに近づくと、あいさつしてくれます。会うたびに、なかよしに。",
            "なかよし ★2 のいきものは、しずくのある方へ、あんないしてくれることがあります。",
            "近くでじっと見ていると、いきもののしぐさを観察できます。図鑑にスタンプがつきます。",
            "はじめて会った一匹は、大きさをはかって図鑑に記録します。ときどき、大物や小さな一匹も。",
            "めったに会えないいきものは、まわりに光のつぶがくるくる回っています。",
            "カタツムリやカブトムシの背中に乗ると、いっしょに運んでもらえます。",
            "写真モード（F2）で、景色をゆっくりながめられます。メニューからも使えます。",
            "設定で、文字の大きさや、カメラの動き方を変えられます。",
            "地図は、ホイールや 2 本指で拡大できます。◎ で、いまいる所がまん中に。",
            "地図や図鑑では、PageUp・PageDown（ゲームパッドは LB・RB）で、となりのページへ。",
            "背伸びをしばらくつづけると、近くの、まだ取っていないしずくの上に、光の目じるしが出ます。",
            "写真モードでは、写真をとって保存したり、いろをセピアやモノクロにしたりできます。",
            "図鑑の「まだ」で、まだ会っていないいきものだけを見られます。ヒントをたよりに、さがしてみよう。",
            "設定の「いきものの声を字幕で出す」で、聞こえた声が画面に出ます。",
            "名所を見つけると、そのあたりに、まだしずくがいくつあるか教えてくれます。",
            "タイトルの「せってい」から、遊ぶ前に音や明るさを変えられます。",
        };

        /// <summary>行き先のエリアのヒント（読み込み画面に、ふつうのヒントとまぜて出す）。</summary>
        public static readonly System.Collections.Generic.Dictionary<string, string[]> AreaTips = new System.Collections.Generic.Dictionary<string, string[]>
        {
            ["forest"] = new[]
            {
                "古い切り株の東がわには、サルノコシカケの階段。休みながら頂まで登れます。",
                "ホコリタケをふむと、ぽよんと弾んで、胞子のけむりが出ます。",
                "丸太のトンネルから光るキノコをたどっていくと、光るキノコの洞に着きます。",
                "草むらの小枝のあいだには、つゆのついたクモの巣。ときどき、きらっと光ります。",
            },
            ["river"] = new[]
            {
                "しぶきの滝のわきの岩の階段を登ると、滝の上の台地へ行けます。台地にも、とびいしがあります。",
                "葉っぱの舟は、岸と中州のあいだを行ったり来たりしています。",
                "上流から流れてくる笹舟は、近づくと少しのあいだ止まります。",
                "睡蓮のよどみでは、ときどき魚がはねます。",
            },
            ["park"] = new[]
            {
                "すべり台は、坂の上で下を向いて乗ると、すべりおりられます。",
                "ブランコに乗ると、だんだん大きくゆれます。シーソーは、乗っている側へかたむきます。",
                "水飲み場のじゃぐちから、ぽたぽたしずくが落ちて、水たまりに波紋が広がります。",
                "砂場の砂の城は、てっぺんの旗のそばまで登れます。",
            },
            ["mountain"] = new[]
            {
                "岩の階段は、平たい岩を一段ずつ登っていきます。いちばん上からは、ふもとが見わたせます。",
                "大きな松の枝の先の、葉のかたまりの上にも乗れます。",
                "岩のすみかの近くで、じっと待っていると、オコジョが顔を出します。",
                "山頂まで登ると、まわりの山なみと雲の海が見えます。",
                "山小屋のとびらに入ると、小屋の中へ行けます。",
            },
            ["hut"] = new[]
            {
                "テーブルへは、となりのベンチから登ると近道。上には、パンくずや山の地図があります。",
                "天井のはりへは、かべの丸太を登っていきます。ツバメの巣は、はりの上。",
                "まきストーブの上では、やかんの湯気がゆらゆら。かけ時計の、こち・こちという音が聞こえます。",
                "かべのすそのネズミの穴のまわりには、ひまわりのたねが落ちています。",
            },
            ["coast"] = new[]
            {
                "大きな巻き貝の口から中へ入ると、波の音がひびいて聞こえます。",
                "磯の岩場の潮だまりをのぞくと、ヒトデやウニが見えます。",
                "干潟の巣穴のそばで、じっと待っていると、シオマネキが顔を出します。",
                "岬の先の大岩のてっぺんからは、沖の小島の灯台が見えます。",
            },
            ["shrine"] = new[]
            {
                "お社の前の鈴緒（紅白のひも）にさわると、鈴が「しゃらん」と鳴ります。",
                "千本鳥居をくぐりぬけると、小さな奥の宮があります。",
                "フクロウは、ご神木の高い枝の上。近づくと、鳥居やお社の屋根へ、音もなく飛んでいきます。",
                "タヌキは、びっくりすると、ころんと死んだふり。しばらく待つと、起きあがります。",
            },
            ["night"] = new[]
            {
                "枯れ沢の谷は、丸木橋でわたれます。谷底へおりて、むこうの土手を登ることもできます。",
                "ミノムシの木の枝の下では、しずかに待つと、ミノムシがみのから顔を出します。",
                "星見の岩のてっぺんからは、月と星がよく見えます。",
                "イノシシは、とてもおくびょう。近づきすぎると、ウリボウといっしょに走っていってしまいます。",
            },
            ["xmas"] = new[]
            {
                "大きなツリーは、プレゼントの箱をふみ台にして、枝の段をつたって登れます。てっぺんには、金の星。",
                "家の窓台まで登ると、あたたかなあかりが、すぐそこに。",
                "ポストのそばの手ぶくろの中では、ヤマネが冬眠中。そっと見ていると、うす目をあけるかも。",
                "ユキウサギは、近づくと、ぴたっと止まって耳を立てます。それから、ぴょーんと遠くへ。",
            },
            ["tutorial"] = new[]
            {
                "練習の森では、うごかし方を、ひとつずつ練習します。光っている所が、つぎの行き先です。",
                "練習は、メニューの「チュートリアルをおわって、森へ」で、いつでもおえられます。",
            },
        };

        /// <summary>読み込み画面の行き先のエリア（そのエリアのヒントを出す）。</summary>
        public string LoadingAreaId { get; set; } = "forest";

        /// <summary>読み込み画面のヒントを 1 つ選ぶ：行き先のエリアのヒントを多めに（4 回に 3 回）。</summary>
        public static string PickTip(string areaId, int salt)
        {
            if (areaId != null && AreaTips.TryGetValue(areaId, out var area) && (salt & 3) != 3)
                return area[Mathf.Abs(salt) % area.Length];
            return Tips[Mathf.Abs(salt) % Tips.Length];
        }

        public string PickTip(int salt) => PickTip(LoadingAreaId, salt);

        /// <summary>クレジット（素材はすべてこのリポジトリのスクリプトで作ったもの）。</summary>
        public const string CreditsText =
            "しゃくとりの森\n\n" +
            "ゲーム・3Dモデル・音楽・効果音：Unity / Blender / Python のスクリプトで生成\n" +
            "フォント：Noto Sans JP（SIL Open Font License 1.1）\n" +
            "エンジン：Unity 6\n\n" +
            "遊んでくれて、ありがとう！";

        readonly Dictionary<int, VisualElement> _miniMarkers = new Dictionary<int, VisualElement>();
        readonly List<VisualElement> _miniGates = new List<VisualElement>();
        readonly List<VisualElement> _miniDots = new List<VisualElement>();
        readonly List<(VisualElement el, Vector2 uv, Vector2 offset)> _bigItems = new List<(VisualElement, Vector2, Vector2)>();

        // 大きな地図の拡大（1 = ぜんぶ見える）と、見えている所の左上（地図の uv）
        float _mapZoom = 1f;
        Vector2 _mapOrigin;
        public const float MapZoomMax = 3f;
        readonly Dictionary<int, Vector2> _mapPointers = new Dictionary<int, Vector2>();
        Vector2 _mapDragStart, _mapOriginStart;
        float _pinchStart, _pinchZoomStart;
        bool _mapDragged;
        VisualElement _mapTools, _mapHereButton, _bigmapView;
        Button _mapZoomIn, _mapZoomOut;
        /// <summary>大きな地図の、集めたしずくの点の数（テスト用）。</summary>
        public int MapTakenCount => _bigmap != null ? _bigmap.Query(className: "map-taken").ToList().Count : 0;
        /// <summary>地図のエリアのボタンの、達成の棒の数（テスト用）。</summary>
        public int AreaChipBarCount => _mapAreas != null ? _mapAreas.Query(className: "area-chip-bar").ToList().Count : 0;
        /// <summary>大きな地図の拡大（1 = ぜんぶ）。</summary>
        public float MapZoom => _mapZoom;
        /// <summary>大きな地図の、見えている所の左上（地図の uv）。</summary>
        public Vector2 MapOrigin => _mapOrigin;
        readonly Dictionary<int, Vector2> _lookPointers = new Dictionary<int, Vector2>();
        readonly Dictionary<string, Button> _tabs = new Dictionary<string, Button>();
        readonly Dictionary<string, VisualElement> _pages = new Dictionary<string, VisualElement>();
        readonly Dictionary<string, VisualElement> _zukanCards = new Dictionary<string, VisualElement>();
        int _joyPointer = -1;
        Vector2 _joyCenter;
        float _bannerUntil, _creatureUntil;
        float _helpTimer;
        float _rotateTimer;
        bool _helpVisible = true;
        string _lastHelpDevice = "";
        string _howtoDevice = "";
        int _lastDrops = -1, _lastPlaces = -1, _lastCreatures = -1;
        bool _touchMode;
        string _tab = "zukan";
        string _selectedSpecies;
        string _cardSpecies;
        PanelSettings _panel;
        Vector2Int _baseResolution;

        const float JoyRadius = 115f;   // スティックの外枠の半径
        const float JoyMax = 80f;       // つまみが動ける距離

        public bool IsMapOpen => !_mapOverlay.ClassListContains("hidden");
        public bool IsPauseOpen => !_pauseOverlay.ClassListContains("hidden");
        public bool IsHowtoOpen => !_howtoOverlay.ClassListContains("hidden");
        public bool IsConfirmOpen => !_confirmOverlay.ClassListContains("hidden");
        public bool IsCompleteOpen => !_completeOverlay.ClassListContains("hidden");
        public bool IsCollectionOpen => !_collectionOverlay.ClassListContains("hidden");
        public bool IsCreditsOpen => _creditsOverlay != null && !_creditsOverlay.ClassListContains("hidden");
        public bool IsTutorialChoiceOpen => _tutorialOverlay != null && !_tutorialOverlay.ClassListContains("hidden");
        public bool AnyOverlayOpen => IsMapOpen || IsPauseOpen || IsHowtoOpen || IsConfirmOpen || IsCompleteOpen || IsCollectionOpen || IsCreditsOpen || IsTutorialChoiceOpen;
        public bool IsPhotoMode => _photoMode;
        public string TitleProgressText => _titleProgress != null ? _titleProgress.text : "";
        public string ContinueText => _continue != null ? _continue.text : "";
        public string LoadingTipText => _loadingTip != null ? _loadingTip.text : "";
        public string PauseSummaryText => _pauseSummary != null ? _pauseSummary.text : "";
        public int QueuedBanners => _bannerQueue.Count;
        public int VisibleCreatureHints => _miniCreatures.Count(e => e.style.display == DisplayStyle.Flex);
        public int MapHintCount => _bigItems.Count(it => it.el.ClassListContains("map-hint"));
        public string ZukanFilter => _zukanFilter;
        public string CreatureCardSub => _creatureCardSub != null ? _creatureCardSub.text : "";
        public Vector4 SafeInsets => _safeInsets;

        /// <summary>ミニマップに近くの未発見のいきものを出すため（GameManager が設定）。</summary>
        public Creatures CreatureSource { get; set; }
        public bool IsBannerVisible => _banner != null && _banner.ClassListContains("banner--show");
        public string BannerTitle => _bannerTitle != null ? _bannerTitle.text : "";
        public int ToastCount => _toasts != null ? _toasts.childCount : 0;
        /// <summary>いま画面に見えているおしらせの文（地図などのうしろでかくれているものは、のぞく）。</summary>
        public List<string> VisibleToastTexts
        {
            get
            {
                var list = new List<string>();
                if (_toasts != null)
                    foreach (var t in _toasts.Children())
                        if (t.resolvedStyle.display != DisplayStyle.None) list.Add(t.Q<Label>(className: "toast-label")?.text ?? "");
                return list;
            }
        }
        /// <summary>出ているおしらせの文（テスト用）。</summary>
        public List<string> ToastTexts
        {
            get
            {
                var list = new List<string>();
                if (_toasts != null)
                    foreach (var t in _toasts.Children()) list.Add(t.Q<Label>(className: "toast-label")?.text ?? "");
                return list;
            }
        }
        /// <summary>図鑑ボタンの、まだ図鑑で見ていない新しいスタンプの数。</summary>
        public int BookBadgeCount => _bookBadgeCount;
        public string PromptText => _prompt != null && _prompt.ClassListContains("prompt--show") ? _promptText.text : "";
        public bool IsHudVisible => _hud != null && !_hud.ClassListContains("hud--hidden");
        public bool IsCreatureCardVisible => _creatureCard != null && _creatureCard.ClassListContains("creature-card--show");
        public string CreatureCardName => _creatureCardName != null ? _creatureCardName.text : "";
        public string CurrentTab => _tab;
        public string SelectedSpecies => _selectedSpecies;
        public string ZukanDetailName => _zukanName != null ? _zukanName.text : "";
        public int ZukanCardCount => _zukanCards.Count;
        public int SkinCardCount => _skinGrid != null ? _skinGrid.Query(className: "skin-card").ToList().Count : 0;
        public int AreaChipCount => _mapAreas != null ? _mapAreas.childCount : 0;
        public string AreaTitle => _areaTitle != null ? _areaTitle.text : "";
        public bool IsTouchMode => _touchMode;
        public bool IsJoystickActive => _joyPointer != -1;
        public VisualElement Root => _root;

        /// <summary>トンネルの近くにいるときのヒント（GameManager が設定）。</summary>
        public string GateHint { get; set; }

        /// <summary>テスト用：タッチ画面かどうかを固定する（null で自動判定）。</summary>
        public bool? ForceTouch { get; set; }

        Vector2Int? _fakeScreen;
        RenderTexture _fakeTarget;

        /// <summary>
        /// テスト用：スマホ・タブレット・PC の画面の大きさをまねる（null で実際の画面にもどす）。
        /// UI は同じ大きさのテクスチャにかくので、レイアウトはその大きさで決まる。
        /// </summary>
        public void EmulateScreen(Vector2Int? size)
        {
            if (_panel == null) return;
            if (_fakeTarget != null)
            {
                _panel.targetTexture = null;
                _fakeTarget.Release();
                Destroy(_fakeTarget);
                _fakeTarget = null;
            }
            _fakeScreen = size;
            if (size is Vector2Int sz)
            {
                _fakeTarget = new RenderTexture(sz.x, sz.y, 0) { name = "EmulatedScreen" };
                _panel.targetTexture = _fakeTarget;
            }
            _safeTimer = 0f;
        }

        /// <summary>
        /// テスト用：まねた画面の、ノッチ・角の丸み・ホームバーで隠れる幅（画面に対する割合。左・上・右・下）。
        /// null なら、まねた画面には隠れる所がない。
        /// </summary>
        public Vector4? FakeSafeArea
        {
            get => _fakeSafeArea;
            set
            {
                _fakeSafeArea = value;
                _safeTimer = 0f;
            }
        }
        Vector4? _fakeSafeArea;

        /// <summary>ノッチなどに隠れない、画面の見える所（パネルの座標）。</summary>
        public Rect SafeRect
        {
            get
            {
                var vt = _root?.panel?.visualTree;
                if (vt == null) return Rect.zero;
                Rect b = vt.worldBound;
                Vector4 i = _safeInsets.x < 0f ? Vector4.zero : _safeInsets;
                return Rect.MinMaxRect(b.xMin + i.x, b.yMin + i.y, b.xMax - i.z, b.yMax - i.w);
            }
        }

        /// <summary>まねた画面の UI がかかれるテクスチャ（テスト用。まねていなければ null）。</summary>
        public RenderTexture EmulatedTarget => _fakeTarget;

        Vector2 ScreenSize => _fakeScreen is Vector2Int f ? new Vector2(f.x, f.y) : new Vector2(Screen.width, Screen.height);

        Collectibles _collect;
        InchwormController _worm;
        Transform _cam;
        WorldAssets _assets;

        void Awake()
        {
            // スマホでは UI を大きくするため基準解像度を変える。終わったら元に戻す（エディタでアセットを書き換えたままにしない）
            var doc = GetComponent<UIDocument>();
            _panel = doc != null ? doc.panelSettings : null;
            if (_panel != null) _baseResolution = _panel.referenceResolution;
        }

        void OnDestroy()
        {
            SaveSystem.Saved -= OnSaved;
            AudioManager.Heard -= OnHeard;
            if (_panel != null && _baseResolution.x > 0) _panel.referenceResolution = _baseResolution;
            if (_fakeTarget != null) EmulateScreen(null);
        }

        void OnEnable()
        {
            EnsureBound();
        }

        void Start()
        {
            EnsureBound();
        }

        /// <summary>UIDocument の木ができてから一度だけ結びつける。</summary>
        bool EnsureBound()
        {
            if (_hud != null) return true;
            var doc = GetComponent<UIDocument>();
            _root = doc != null ? doc.rootVisualElement : null;
            if (_root == null || _root.Q("hud") == null) return false;
            if (bodyFont != null) _root.style.unityFontDefinition = FontDefinition.FromFont(bodyFont);
            Bind();
            return true;
        }

        T Q<T>(string name) where T : VisualElement => _root.Q<T>(name);

        void Bind()
        {
            _hud = Q<VisualElement>("hud");
            _look = Q<VisualElement>("look-area");
            _loading = Q<VisualElement>("loading");
            _loadingFill = Q<VisualElement>("loading-fill");
            _title = Q<VisualElement>("title-overlay");
            TitleDemoView = Q<VisualElement>("title-demo");
            var logo = Q<Label>("logo");
            logo?.RegisterCallback<PointerDownEvent>(_ => LogoTapped?.Invoke());
            _fade = Q<VisualElement>("fade");
            _mapOverlay = Q<VisualElement>("map-overlay");
            _pauseOverlay = Q<VisualElement>("pause-overlay");
            _howtoOverlay = Q<VisualElement>("howto-overlay");
            _confirmOverlay = Q<VisualElement>("confirm-overlay");
            _completeOverlay = Q<VisualElement>("complete-overlay");
            _collectionOverlay = Q<VisualElement>("collection-overlay");
            _banner = Q<VisualElement>("banner");
            _bannerSub = Q<Label>("banner-sub");
            _bannerTitle = Q<Label>("banner-title");
            _bannerDesc = Q<Label>("banner-desc");
            _creatureCard = Q<VisualElement>("creature-card");
            _creatureCardImg = Q<VisualElement>("creature-card-img");
            _creatureCardName = Q<Label>("creature-card-name");
            _creatureCardDesc = Q<Label>("creature-card-desc");
            _toasts = Q<VisualElement>("toasts");
            _prompt = Q<VisualElement>("prompt");
            _promptKey = Q<Label>("prompt-key");
            _promptText = Q<Label>("prompt-text");
            _help = Q<VisualElement>("help");
            _helpHint = Q<Label>("help-hint");
            _rotateHint = Q<Label>("rotate-hint");
            _touch = Q<VisualElement>("touch");
            _moveZone = Q<VisualElement>("move-zone");
            _joystick = Q<VisualElement>("joystick");
            _knob = Q<VisualElement>("joystick-knob");
            _areaTitle = Q<Label>("area-title");
            _dropLabel = Q<Label>("drop-label");
            _dropCount = Q<Label>("drop-count");
            _placeCount = Q<Label>("place-count");
            _creatureCount = Q<Label>("creature-count");
            _areaName = Q<Label>("area-name");
            // 左上の数をタップすると「きろく」、場所の名前・ミニマップをタップすると地図
            var objectives = Q<VisualElement>("objectives");
            if (objectives != null)
            {
                objectives.pickingMode = PickingMode.Position;
                objectives.RegisterCallback<ClickEvent>(e => { if (!AnyOverlayOpen && !_photoMode) { AudioManager.Instance?.Click(); ShowCollection(true, "record"); } });
            }
            _areaName.pickingMode = PickingMode.Position;
            _areaName.RegisterCallback<ClickEvent>(e => { if (!AnyOverlayOpen && !_photoMode) ShowMap(true); });
            Q<VisualElement>("minimap")?.RegisterCallback<ClickEvent>(e => { if (!AnyOverlayOpen && !_photoMode) ShowMap(true); });
            _minimapMask = Q<VisualElement>("minimap-mask");
            _minimapImage = Q<VisualElement>("minimap-image");
            _minimapPlayer = Q<VisualElement>("minimap-player");
            _bigmap = Q<VisualElement>("bigmap");
            _bigmapPlayer = Q<VisualElement>("bigmap-player");
            _mapTitle = Q<Label>("map-title");
            _mapSummary = Q<Label>("map-summary");
            _mapAreas = Q<VisualElement>("map-areas");
            _legend = Q<ScrollView>("map-legend");
            _zukanGrid = Q<ScrollView>("zukan-grid");
            _zukanImg = Q<VisualElement>("zukan-img");
            _zukanFilter = SaveSystem.Settings.zukanFilter ?? "";
            // 図鑑の絵をタップすると、大きく（もう一度で、もとの大きさ）
            _zukanImg.pickingMode = PickingMode.Position;
            _zukanImg.RegisterCallback<ClickEvent>(e => _zukanImg.ToggleInClassList("zukan-img--big"));
            _zukanName = Q<Label>("zukan-name");
            _zukanArea = Q<Label>("zukan-area");
            _zukanGo = Q<VisualElement>("zukan-go");
            _zukanHabitat = Q<VisualElement>("zukan-habitat");
            _zukanHabitatTitle = Q<Label>("zukan-habitat-title");
            _zukanDetail = Q<ScrollView>("zukan-detail");
            _zukanDesc = Q<Label>("zukan-desc");
            _zukanFriend = Q<VisualElement>("zukan-friend");
            _skinGrid = Q<VisualElement>("skin-grid");
            _recordList = Q<VisualElement>("record-list");
            _confirmText = Q<Label>("confirm-text");
            _completeTitle = Q<Label>("complete-title");
            _completeText = Q<Label>("complete-text");
            _continue = Q<Button>("btn-continue");
            _qLow = Q<Button>("q-low");
            _qHigh = Q<Button>("q-high");
            _sens = Q<Slider>("set-sens");
            _music = Q<Slider>("set-music");
            _sfx = Q<Slider>("set-sfx");
            _invert = Q<Toggle>("set-invert");
            _invertX = Q<Toggle>("set-invertx");
            _autoCam = Q<Toggle>("set-autocam");
            _minimapRot = Q<Toggle>("set-minimap");
            _autosave = Q<Toggle>("set-autosave");
            _motion = Q<Toggle>("set-motion");
            _vibrate = Q<Toggle>("set-vibrate");
            _observe = Q<Toggle>("set-observe");
            _master = Q<Slider>("set-master");
            _bright = Q<Slider>("set-bright");
            _invertZoom = Q<Toggle>("set-invertzoom");
            _leftHand = Q<Toggle>("set-lefthand");
            _tapToWalk = Q<Toggle>("set-taptowalk");
            _captions = Q<Toggle>("set-captions");
            _pauseBlur = Q<Toggle>("set-pauseblur");
            _longNotice = Q<Toggle>("set-longnotice");
            _ambience = Q<Slider>("set-ambience");
            _fov = Q<Slider>("set-fov");
            _tNormal = Q<Button>("t-normal");
            _tLarge = Q<Button>("t-large");
            _reticle = Q<VisualElement>("reticle");
            _reticleText = Q<Label>("reticle-text");
            _saveIndicator = Q<VisualElement>("save-indicator");
            _creatureCardSub = Q<Label>("creature-card-sub");
            _silkLabel = Q<Label>("btn-silk-label");
            _silkTop = Q<Label>("btn-silk-top");
            _silkButton = Q<VisualElement>("btn-silk");
            _minimapNorth = _root.Q<Label>(className: "minimap-north");
            _creditsOverlay = Q<VisualElement>("credits-overlay");
            _tutorial = Q<VisualElement>("tutorial");
            _tutorialCard = Q<VisualElement>("tutorial-card");
            _tutorialStep = Q<Label>("tutorial-step");
            _tutorialTitle = Q<Label>("tutorial-title");
            _tutorialText = Q<Label>("tutorial-text");
            _tutorialNote = Q<Label>("tutorial-note");
            _tutorialOverlay = Q<VisualElement>("tutorial-overlay");
            _tutorialKeys = Q<VisualElement>("tutorial-keys");
            _tutorialProgress = Q<VisualElement>("tutorial-progress");
            _tutorialProgressFill = Q<VisualElement>("tutorial-progress-fill");
            _tutorialGuide = Q<VisualElement>("tutorial-guide");
            _tutorialMark = Q<VisualElement>("tutorial-mark");
            _tutorialMarkLabel = Q<Label>("tutorial-mark-label");
            _tutorialArrow = Q<Label>("tutorial-arrow");
            _wormZzz = Q<Label>("worm-zzz");
            _photoHint = Q<VisualElement>("photo-hint");
            _photoBar = Q<VisualElement>("photo-bar");
            _titleProgress = Q<Label>("title-progress");
            _version = Q<Label>("version");
            _loadingTip = Q<Label>("loading-tip");
            _pauseSummary = Q<Label>("pause-summary");
            _sprintToggle = Q<Toggle>("set-sprinttoggle");
            _aimToggle = Q<Toggle>("set-aimtoggle");
            _wallUpToggle = Q<Toggle>("set-wallup");
            _helpToggle = Q<Toggle>("set-help");
            if (_continue != null) _continueBase = _continue.text;
            if (_version != null) _version.text = "ver. " + Application.version;
            var credits = Q<Label>("credits-text");
            if (credits != null) credits.text = CreditsText;
            if (_loadingTip != null) _loadingTip.text = PickTip(UnityEngine.Random.Range(0, 1000));

            _tabs["zukan"] = Q<Button>("tab-zukan");
            _tabs["skin"] = Q<Button>("tab-skin");
            _tabs["record"] = Q<Button>("tab-record");
            _pages["zukan"] = Q<VisualElement>("page-zukan");
            _pages["skin"] = Q<VisualElement>("page-skin");
            _pages["record"] = Q<VisualElement>("page-record");

            foreach (var e in _root.Query<Label>(className: "logo").ToList()) SetTitleFont(e);
            foreach (var e in _root.Query<Label>(className: "loading-logo").ToList()) SetTitleFont(e);
            SetTitleFont(_bannerTitle);

            Click("btn-continue", () => ContinuePressed?.Invoke());
            // はじめから：いまの記録を消してよいか（記録があるとき）、つぎに、練習（チュートリアル）をするか
            Click("btn-new", () =>
            {
                if (SaveSystem.HasSave)
                    Confirm("いまの記録を消して、はじめから遊びますか？", () => ShowTutorialChoice(true));
                else ShowTutorialChoice(true);
            });
            Click("tutorial-yes", () =>
            {
                ShowTutorialChoice(false);
                TutorialPressed?.Invoke();
            });
            Click("tutorial-no", () =>
            {
                ShowTutorialChoice(false);
                NewGamePressed?.Invoke();
            });
            Click("tutorial-back", () => ShowTutorialChoice(false));
            Click("tutorial-end", () => TutorialEndPressed?.Invoke());
            Click("btn-howto", () => ShowHowto(true));
            Click("howto-close", () => ShowHowto(false));
            Click("pause-howto", () => ShowHowto(true));
            Click("pause-collection", () => ShowCollection(true));
            Click("resume", () => ResumePressed?.Invoke());
            Click("menu-button", () => TogglePause());
            Click("map-button", () => ToggleMap());
            Click("map-close", () => ShowMap(false));
            Click("collection-button", () => ToggleCollection());
            Click("collection-close", () => ShowCollection(false));
            Click("tab-zukan", () => SelectTab("zukan"));
            Click("tab-skin", () => SelectTab("skin"));
            Click("tab-record", () => SelectTab("record"));
            Click("fullscreen-button", ToggleFullscreen);
            Click("fullscreen", ToggleFullscreen);
            Click("to-title", () => ToTitlePressed?.Invoke());
            Click("reset", () => Confirm("集めたしずく・名所・図鑑の記録を消して、最初からやり直しますか？", () => ResetPressed?.Invoke()));
            Click("confirm-no", () => ShowConfirm(false));
            Click("confirm-yes", () =>
            {
                ShowConfirm(false);
                _confirmAction?.Invoke();
            });
            Click("complete-close", () => ShowComplete(false, ""));
            Click("q-low", () => SetQuality(0));
            Click("q-high", () => SetQuality(1));
            Click("t-normal", () => SetTextSize(0));
            Click("t-large", () => SetTextSize(1));
            Click("save-now", () => SaveRequested?.Invoke());
            Click("rescue", () => Confirm("最後に安全だった場所へもどりますか？（動けなくなったときに使ってください）", () => RescueRequested?.Invoke()));
            Click("btn-credits", () => ShowCredits(true));
            Click("credits-close", () => ShowCredits(false));
            // 窓の外（うす暗い所）をタップすると、閉じる
            CloseOnBackdrop(_mapOverlay, () => ShowMap(false));
            CloseOnBackdrop(_pauseOverlay, () => { if (_pauseFromTitle) ShowSettingsFromTitle(false); else ResumePressed?.Invoke(); });
            CloseOnBackdrop(_collectionOverlay, () => ShowCollection(false));
            CloseOnBackdrop(_howtoOverlay, () => ShowHowto(false));
            CloseOnBackdrop(_confirmOverlay, () => ShowConfirm(false));
            CloseOnBackdrop(_creditsOverlay, () => ShowCredits(false));
            CloseOnBackdrop(_tutorialOverlay, () => ShowTutorialChoice(false));
            CloseOnBackdrop(_completeOverlay, () => ShowComplete(false, ""));
            Click("photo", () => PhotoRequested?.Invoke());
            Click("reset-settings", () => Confirm("設定を、ぜんぶ最初の状態にもどしますか？（セーブした記録は消えません）", () =>
            {
                SaveSystem.ResetSettings();
                RefreshSettingsUI();
                ApplySettings();
                QualityChanged?.Invoke(SaveSystem.Settings.quality);
                UiToast("設定を最初の状態にもどしました", "icon-menu");
            }));
            // いきもののカードをタップすると、図鑑のそのいきもののページを開く
            _creatureCard.RegisterCallback<ClickEvent>(e =>
            {
                if (!IsCreatureCardVisible || _cardSpecies == null) return;
                ShowCollection(true, "zukan");
                ShowSpecies(_cardSpecies);
            });
            SaveSystem.Saved += OnSaved;

            RefreshSettingsUI();
            _sens.RegisterValueChangedCallback(e => { SaveSystem.Settings.sensitivity = e.newValue; ApplySettings(); });
            _music.RegisterValueChangedCallback(e => { SaveSystem.Settings.music = e.newValue; ApplySettings(); });
            _sfx.RegisterValueChangedCallback(e =>
            {
                SaveSystem.Settings.sfx = e.newValue;
                ApplySettings();
                // 動かすと、その大きさの音を少し鳴らす（0.15 秒に 1 回まで）
                if (Time.unscaledTime - _sfxPreviewAt > 0.15f)
                {
                    _sfxPreviewAt = Time.unscaledTime;
                    AudioManager.Instance?.Click();
                }
            });
            _ambience.RegisterValueChangedCallback(e => { SaveSystem.Settings.ambience = e.newValue; ApplySettings(); });
            _fov.RegisterValueChangedCallback(e => { SaveSystem.Settings.fov = e.newValue; ApplySettings(); });
            _invert.RegisterValueChangedCallback(e => { SaveSystem.Settings.invertY = e.newValue; ApplySettings(); });
            _invertX.RegisterValueChangedCallback(e => { SaveSystem.Settings.invertX = e.newValue; ApplySettings(); });
            _autoCam.RegisterValueChangedCallback(e => { SaveSystem.Settings.autoCamera = e.newValue; ApplySettings(); });
            _minimapRot.RegisterValueChangedCallback(e => { SaveSystem.Settings.minimapRotate = e.newValue; ApplySettings(); });
            _autosave.RegisterValueChangedCallback(e => { SaveSystem.Settings.autosave = e.newValue; ApplySettings(); });
            _motion.RegisterValueChangedCallback(e => { SaveSystem.Settings.reduceMotion = e.newValue; ApplySettings(); });
            _vibrate.RegisterValueChangedCallback(e => { SaveSystem.Settings.vibration = e.newValue; ApplySettings(); });
            _observe?.RegisterValueChangedCallback(e => { SaveSystem.Settings.observeNotice = e.newValue; ApplySettings(); });
            _master?.RegisterValueChangedCallback(e => { SaveSystem.Settings.master = e.newValue; ApplySettings(); });
            _bright?.RegisterValueChangedCallback(e => { SaveSystem.Settings.brightness = e.newValue; ApplySettings(); });
            _invertZoom?.RegisterValueChangedCallback(e => { SaveSystem.Settings.invertZoom = e.newValue; ApplySettings(); });
            _leftHand?.RegisterValueChangedCallback(e => { SaveSystem.Settings.leftHanded = e.newValue; EndJoystick(); ApplySettings(); });
            _tapToWalk?.RegisterValueChangedCallback(e => { SaveSystem.Settings.tapToWalk = e.newValue; ApplySettings(); });
            _captions?.RegisterValueChangedCallback(e => { SaveSystem.Settings.captions = e.newValue; ApplySettings(); });
            _pauseBlur?.RegisterValueChangedCallback(e => { SaveSystem.Settings.pauseOnBlur = e.newValue; ApplySettings(); });
            _longNotice?.RegisterValueChangedCallback(e => { SaveSystem.Settings.longNotices = e.newValue; ApplySettings(); });
            Click("mm-small", () => { SaveSystem.Settings.minimapSize = 0; ApplySettings(); });
            Click("mm-normal", () => { SaveSystem.Settings.minimapSize = 1; ApplySettings(); });
            Click("mm-large", () => { SaveSystem.Settings.minimapSize = 2; ApplySettings(); });
            Click("ts-normal", () => { SaveSystem.Settings.touchSize = 0; ApplySettings(); });
            Click("ts-large", () => { SaveSystem.Settings.touchSize = 1; ApplySettings(); });
            Click("camera-reset", () =>
            {
                CameraResetRequested?.Invoke();
                UiToast("カメラの距離を、はじめにもどしました", "icon-menu");
            });
            Click("btn-settings", () => ShowSettingsFromTitle(true));
            Click("photo-shot", () => PhotoShotRequested?.Invoke());
            Click("photo-filter", () => PhotoFilterRequested?.Invoke());
            Click("photo-worm", () => PhotoWormRequested?.Invoke());
            // 写真モードのボタンを押しても、写真モードからもどらない（画面のタップは、もどる）
            _photoBar?.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            _photoBar?.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            Click("settings-close", () => ShowSettingsFromTitle(false));
            _sprintToggle?.RegisterValueChangedCallback(e =>
            {
                SaveSystem.Settings.sprintToggle = e.newValue;
                if (!e.newValue) GameInput.ClearSprintLatch();
                ApplySettings();
            });
            _aimToggle?.RegisterValueChangedCallback(e => { SaveSystem.Settings.aimToggle = e.newValue; ApplySettings(); });
            _wallUpToggle?.RegisterValueChangedCallback(e => { SaveSystem.Settings.wallStickUp = e.newValue; ApplySettings(); });
            _helpToggle?.RegisterValueChangedCallback(e =>
            {
                SaveSystem.Settings.showHelp = e.newValue;
                SetHelpVisible(e.newValue);
                _helpTimer = -999f;
                ApplySettings();
            });

            _bigmap.RegisterCallback<GeometryChangedEvent>(e => ApplyMapView());
            _bigmap.parent.RegisterCallback<GeometryChangedEvent>(e => FitBigMap());
            BuildMapTools();
            // 地図をタップすると、見つけた名所・行ったことのあるエリアへすぐ移動（ドラッグで地図を動かしたときは、のぞく）
            _bigmap.RegisterCallback<ClickEvent>(e =>
            {
                if (_mapDragged) { _mapDragged = false; return; }
                float size = Size(_bigmap, 614f);
                TapBigMap(ScreenToMap(_bigmap.WorldToLocal(e.position), size));
            });
            // ホイール・2 本指のピンチで拡大・縮小、ドラッグで動かす
            _bigmap.RegisterCallback<WheelEvent>(e =>
            {
                SetMapZoom(_mapZoom * (e.delta.y < 0f ? 1.25f : 0.8f), _bigmap.WorldToLocal(e.mousePosition));
                e.StopPropagation();
            });
            _bigmap.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.target != _bigmap) return;   // ＋・－ボタンなど
                Vector2 p = _bigmap.WorldToLocal(e.position);
                _mapPointers[e.pointerId] = p;
                if (_mapPointers.Count == 1)
                {
                    _mapDragStart = p;
                    _mapOriginStart = _mapOrigin;
                    _mapDragged = false;
                }
                else if (_mapPointers.Count == 2)
                {
                    _pinchStart = MapPointerSpread();
                    _pinchZoomStart = _mapZoom;
                    _mapDragged = true;
                }
                _bigmap.CapturePointer(e.pointerId);
            });
            _bigmap.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_mapPointers.ContainsKey(e.pointerId)) return;
                Vector2 p = _bigmap.WorldToLocal(e.position);
                _mapPointers[e.pointerId] = p;
                if (_mapPointers.Count >= 2)
                {
                    if (_pinchStart > 1f) SetMapZoom(_pinchZoomStart * MapPointerSpread() / _pinchStart, MapPointerMid());
                    return;
                }
                Vector2 d = p - _mapDragStart;
                if (d.magnitude > 8f) _mapDragged = true;
                if (_mapDragged && _mapZoom > 1.001f)
                {
                    _mapOrigin = _mapOriginStart - d / (_mapZoom * Size(_bigmap, 614f));
                    ApplyMapView();
                }
            });
            void EndMapPointer(int id)
            {
                _mapPointers.Remove(id);
                if (_bigmap.HasPointerCapture(id)) _bigmap.ReleasePointer(id);
                if (_mapPointers.Count == 1)
                {
                    // ピンチから 1 本にもどった：その指で、つづけて動かせる
                    foreach (var v in _mapPointers.Values) _mapDragStart = v;
                    _mapOriginStart = _mapOrigin;
                }
            }
            _bigmap.RegisterCallback<PointerUpEvent>(e => EndMapPointer(e.pointerId));
            _bigmap.RegisterCallback<PointerCancelEvent>(e => EndMapPointer(e.pointerId));
            _root.RegisterCallback<GeometryChangedEvent>(e => UpdateLayoutClasses());

            SetupLookArea();
            SetupTouch();
            _root.RegisterCallback<PointerDownEvent>(e => _touchActiveAt = Time.unscaledTime, TrickleDown.TrickleDown);
            BuildHowtoGrid();
            // いきものの声の字幕（設定でオン）
            // 切りかえで入れている動き（はやく・ねらう・ゆっくり歩き）と、おまかせ歩きの印
            _modes = new Label { name = "modes", pickingMode = PickingMode.Ignore };
            _modes.AddToClassList("modes");
            _hud.Add(_modes);
            _caption = new Label { name = "caption", pickingMode = PickingMode.Ignore };
            _caption.AddToClassList("caption");
            _hud.Add(_caption);
            AudioManager.Heard -= OnHeard;
            AudioManager.Heard += OnHeard;
            ApplySettings(false);
        }

        /// <summary>いきものの声：設定の「字幕」がオンで、ある大きさ以上で聞こえたら、画面の下に出す（同じ声がつづいたら、1 つのまま）。</summary>
        void OnHeard(string text, float volume)
        {
            if (_caption == null || !SaveSystem.Settings.captions || volume < 0.12f || _photoMode) return;
            _caption.text = "♪ " + text;
            _caption.AddToClassList("caption--show");
            _captionUntil = Time.unscaledTime + 2.6f;
        }

        public static readonly string[] PhotoFilters = { "ふつう", "セピア", "モノクロ", "あざやか" };

        /// <summary>写真モードのボタンの字（いまのいろと、しゃくとりむしをかくしているか）。</summary>
        public void SetPhotoLabels(int filter, bool wormHidden)
        {
            var f = Q<Button>("photo-filter");
            if (f != null) f.text = "いろ：" + PhotoFilters[Mathf.Clamp(filter, 0, PhotoFilters.Length - 1)];
            var w = Q<Button>("photo-worm");
            if (w != null) w.text = wormHidden ? "むしを出す" : "むしをかくす";
            if (_photoHint is Label hint)
                hint.text = Device == "pad" ? $"写真モード（{GameInput.PadLabel("A")} とる・{GameInput.PadLabel("X")} いろ・{GameInput.PadLabel("Y")} むしをかくす・{GameInput.PadLabel("Menu")} もどる）"
                          : Device == "touch" ? "写真モード（画面をタップでもどる）"
                          : "写真モード（Enter とる・B いろ・E むしをかくす・F2 もどる）";
        }

        /// <summary>切りかえで入れている動きと、おまかせ歩き（画面の左下の小さな字）。</summary>
        public string ModesText
        {
            get
            {
                // 毎フレーム文字を作らない（入っているものが、かわったときだけ）
                int key = (AutoWalking ? 1 : 0) | (GameInput.SprintLatched ? 2 : 0) | (GameInput.SlowLatched ? 4 : 0) | (GameInput.AimLatched ? 8 : 0);
                if (key == _modesKey) return _modesCache;
                _modesKey = key;
                var list = new List<string>();
                if (AutoWalking) list.Add("おまかせ歩き中（スティックでやめる）");
                if (GameInput.SprintLatched) list.Add("はやく：オン");
                if (GameInput.SlowLatched) list.Add("ゆっくり歩き：オン");
                if (GameInput.AimLatched) list.Add("ねらう：オン");
                _modesCache = string.Join("　", list);
                return _modesCache;
            }
        }

        /// <summary>いま出ている字幕（出ていなければ空。テスト用）。</summary>
        public string CaptionText => _caption != null && _caption.ClassListContains("caption--show") ? _caption.text : "";

        /// <summary>保存されている設定を、メニューの見た目にそろえる（値を変えたイベントは出さない）。</summary>
        public void RefreshSettingsUI()
        {
            if (_sens == null) return;
            var s = SaveSystem.Settings;
            _sens.SetValueWithoutNotify(s.sensitivity);
            _music.SetValueWithoutNotify(s.music);
            _sfx.SetValueWithoutNotify(s.sfx);
            _ambience.SetValueWithoutNotify(s.ambience);
            _fov.SetValueWithoutNotify(s.fov);
            _invert.SetValueWithoutNotify(s.invertY);
            _invertX.SetValueWithoutNotify(s.invertX);
            _autoCam.SetValueWithoutNotify(s.autoCamera);
            _minimapRot.SetValueWithoutNotify(s.minimapRotate);
            _autosave.SetValueWithoutNotify(s.autosave);
            _motion.SetValueWithoutNotify(s.reduceMotion);
            _vibrate.SetValueWithoutNotify(s.vibration);
            _observe?.SetValueWithoutNotify(s.observeNotice);
            _sprintToggle?.SetValueWithoutNotify(s.sprintToggle);
            _aimToggle?.SetValueWithoutNotify(s.aimToggle);
            _wallUpToggle?.SetValueWithoutNotify(s.wallStickUp);
            _helpToggle?.SetValueWithoutNotify(s.showHelp);
            _master?.SetValueWithoutNotify(s.master);
            _bright?.SetValueWithoutNotify(s.brightness);
            _invertZoom?.SetValueWithoutNotify(s.invertZoom);
            _leftHand?.SetValueWithoutNotify(s.leftHanded);
            _tapToWalk?.SetValueWithoutNotify(s.tapToWalk);
            _captions?.SetValueWithoutNotify(s.captions);
            _pauseBlur?.SetValueWithoutNotify(s.pauseOnBlur);
            _longNotice?.SetValueWithoutNotify(s.longNotices);
            ApplySettings(false);
        }

        /// <summary>タイトルの「せってい」：メニューを、設定だけで開く（つづける・タイトルへ などは出さない）。</summary>
        public void ShowSettingsFromTitle(bool show)
        {
            _pauseFromTitle = show;
            _pauseOverlay.EnableInClassList("pause--title", show);
            if (show)
            {
                RefreshSettingsUI();
                // メニューの上に出すので、タイトルより前面に
                _pauseOverlay.BringToFront();
                Q<Button>("settings-close")?.Focus();
            }
            _pauseOverlay.EnableInClassList("hidden", !show);
            OverlayChanged?.Invoke();
        }

        /// <summary>タイトルの「せってい」から開いた設定か。</summary>
        public bool IsTitleSettingsOpen => _pauseFromTitle && IsPauseOpen;

        /// <summary>スライダーの名前のうしろに、いまの値（「BGM の音量（55%）」）。</summary>
        static void ShowSliderValue(Slider s, string name, string value)
        {
            if (s != null) s.label = $"{name}（{value}）";
        }

        void OnSaved()
        {
            _saveShowUntil = Time.unscaledTime + 1.6f;
        }

        public bool IsSaveIndicatorVisible => _saveIndicator != null && _saveIndicator.ClassListContains("save-indicator--show");
        public bool IsReticleVisible => _reticle != null && !_reticle.ClassListContains("hidden");
        public string ReticleText => _reticleText != null ? _reticleText.text : "";

        void SetTextSize(int size)
        {
            SaveSystem.Settings.textSize = size;
            ApplySettings();
        }

        void SetTitleFont(VisualElement e)
        {
            if (e != null && titleFont != null) e.style.unityFontDefinition = FontDefinition.FromFont(titleFont);
        }

        void Click(string name, Action a)
        {
            var b = Q<Button>(name);
            if (b == null) return;
            b.clicked += () =>
            {
                AudioManager.Instance?.Click();
                a();
            };
        }

        public void ApplySettings() => ApplySettings(true);

        public void ApplySettings(bool save)
        {
            var s = SaveSystem.Settings;
            GameInput.LookSensitivity = s.sensitivity;
            GameInput.InvertY = s.invertY;
            GameInput.InvertX = s.invertX;
            _qLow.EnableInClassList("chip--on", s.quality == 0);
            _qHigh.EnableInClassList("chip--on", s.quality != 0);
            _tNormal.EnableInClassList("chip--on", s.textSize == 0);
            _tLarge.EnableInClassList("chip--on", s.textSize != 0);
            AudioListener.volume = Mathf.Clamp01(s.master);
            Q<Button>("mm-small")?.EnableInClassList("chip--on", s.minimapSize == 0);
            Q<Button>("mm-normal")?.EnableInClassList("chip--on", s.minimapSize == 1);
            Q<Button>("mm-large")?.EnableInClassList("chip--on", s.minimapSize == 2);
            Q<Button>("ts-normal")?.EnableInClassList("chip--on", s.touchSize == 0);
            Q<Button>("ts-large")?.EnableInClassList("chip--on", s.touchSize != 0);
            var mm = Q<VisualElement>("minimap");
            if (mm != null)
            {
                // 右上をそのままに、大きく・小さく（右どなりのボタンに重ならない）
                float k = s.minimapSize == 0 ? 0.78f : s.minimapSize == 2 ? 1.25f : 1f;
                mm.style.transformOrigin = new TransformOrigin(Length.Percent(100f), Length.Percent(0f));
                mm.style.scale = new Scale(new Vector2(k, k));
            }
            _touch?.EnableInClassList("touch--large", s.touchSize != 0);
            _touch?.EnableInClassList("touch--left", s.leftHanded);
            // スライダーの、いまの値
            ShowSliderValue(_master, "全体の音量", $"{Mathf.RoundToInt(s.master * 100f)}%");
            ShowSliderValue(_music, "BGM の音量", $"{Mathf.RoundToInt(s.music * 100f)}%");
            ShowSliderValue(_sfx, "効果音の音量", $"{Mathf.RoundToInt(s.sfx * 100f)}%");
            ShowSliderValue(_ambience, "環境音の音量", $"{Mathf.RoundToInt(s.ambience * 100f)}%");
            ShowSliderValue(_sens, "カメラ感度", $"{s.sensitivity:0.0}");
            ShowSliderValue(_fov, "見える広さ", $"{Mathf.RoundToInt(s.fov)}°");
            ShowSliderValue(_bright, "明るさ", Mathf.Abs(s.brightness) < 0.05f ? "ふつう" : s.brightness > 0f ? $"+{Mathf.RoundToInt(s.brightness * 10f)}" : $"{Mathf.RoundToInt(s.brightness * 10f)}");
            SettingsApplied?.Invoke();
            // スライダーを動かしている間に何度も書きこまないよう、少しあとでまとめて保存する
            if (save) SaveSystem.SaveSettingsSoon();
        }

        void SetQuality(int q)
        {
            SaveSystem.Settings.quality = q;
            ApplySettings();
            QualityChanged?.Invoke(q);
        }

        static void ToggleFullscreen()
        {
            Screen.fullScreen = !Screen.fullScreen;
        }

        /// <summary>エリアを作るたびに呼ぶ（地図・目標・図鑑を今のエリアに合わせる）。</summary>
        public void Init(Collectibles collect, InchwormController worm, Transform cam, Texture2D map, WorldAssets assets = null)
        {
            EnsureBound();
            _collect = collect;
            _worm = worm;
            _cam = cam;
            if (assets != null) _assets = assets;
            _minimapImage.style.backgroundImage = new StyleBackground(map);
            _bigmap.style.backgroundImage = new StyleBackground(map);
            _mapTexture = map;
            var area = collect != null ? collect.Area : Areas.Current;
            _areaTitle.text = area.Subtitle;
            _dropLabel.text = area.DropName;
            _mapTitle.text = area.DisplayName + "の地図";
            _areaName.text = "";
            _lastDrops = _lastPlaces = _lastCreatures = -1;
            BuildMarkers();
            RefreshCounts(true);
        }

        // ------------------------------------------------------------------
        // 画面の切り替え
        // ------------------------------------------------------------------
        public void SetLoading(float progress)
        {
            if (!EnsureBound()) return;
            _loadingFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
        }

        void NextTip()
        {
            if (_loadingTip == null) return;
            _tipIndex = (_tipIndex + 1 + UnityEngine.Random.Range(0, 7)) % 1000;
            _loadingTip.text = PickTip(_tipIndex);
            _tipTimer = 0f;
        }

        /// <summary>エリア移動のときにもう一度読み込み画面を出す。</summary>
        public void ShowLoading()
        {
            if (!EnsureBound()) return;
            _loading.RemoveFromClassList("hidden");
            _loading.RemoveFromClassList("loading--out");
            _loading.pickingMode = PickingMode.Position;
            NextTip();
            SetLoading(0f);
        }

        public bool IsLoadingVisible => _loading != null && !_loading.ClassListContains("hidden") && !_loading.ClassListContains("loading--out");

        public void HideLoading()
        {
            _loading.AddToClassList("loading--out");
            _loading.pickingMode = PickingMode.Ignore;
            _loading.schedule.Execute(() =>
            {
                if (_loading.ClassListContains("loading--out")) _loading.AddToClassList("hidden");
            }).StartingIn(900);
        }

        public void ShowTitle(bool show)
        {
            if (show)
            {
                _title.RemoveFromClassList("hidden");
                _title.RemoveFromClassList("title-overlay--out");
                _continue.style.display = SaveSystem.HasSave ? DisplayStyle.Flex : DisplayStyle.None;
                RefreshTitleProgress();
                SetPhotoMode(false);
                _hud.AddToClassList("hud--hidden");
                _hud.pickingMode = PickingMode.Ignore;
                _continue.Focus();
            }
            else
            {
                _title.AddToClassList("title-overlay--out");
                _title.schedule.Execute(() => _title.AddToClassList("hidden")).StartingIn(800);
                _hud.RemoveFromClassList("hud--hidden");
                _helpTimer = 0f;
                SetHelpVisible(SaveSystem.Settings.showHelp);
            }
        }

        /// <summary>タイトルに、前回の続きの場所と集めた数を出す。</summary>
        public void RefreshTitleProgress()
        {
            if (_titleProgress == null || _continue == null) return;
            if (!SaveSystem.HasSave)
            {
                _continue.text = _continueBase;
                _titleProgress.text = "";
                return;
            }
            var d = SaveSystem.Data;
            var area = Areas.Get(d.area) ?? Areas.Forest;
            _continue.text = $"{_continueBase}（{area.DisplayName}）";
            _titleProgress.text = $"しずく {Collectibles.AllCollectedDrops} / {Areas.TotalDrops}　名所 {Collectibles.AllDiscoveredPlaces} / {Areas.TotalLandmarks}　" +
                                  $"いきもの {Creatures.DiscoveredCount} / {SpeciesCatalog.Count}　（{PlayTimeText(d.playTime)}" +
                                  (string.IsNullOrEmpty(d.lastDay) ? "" : $"・さいごに遊んだ日 {d.lastDay.Substring(5).Replace('-', '/')}") + "）";
        }

        /// <summary>あそんだ時間を「1時間 5分」「12分」のように書く。</summary>
        public static string PlayTimeText(float seconds)
        {
            int t = Mathf.Max(0, ShakuMath.FloorToIntSafe(seconds));
            return t >= 3600 ? $"{t / 3600}時間 {t / 60 % 60}分" : $"{t / 60}分";
        }

        /// <summary>全体の達成度（しずく・名所・いきもの を合わせた割合、0〜100）。</summary>
        public static int CompletionPercent()
        {
            int total = Areas.TotalDrops + Areas.TotalLandmarks + SpeciesCatalog.Count;
            int got = Collectibles.AllCollectedDrops + Collectibles.AllDiscoveredPlaces + Creatures.DiscoveredCount;
            return total > 0 ? Mathf.Clamp(Mathf.FloorToInt(100f * got / total), 0, 100) : 0;
        }

        /// <summary>タイトルのうしろの、デモ映像を出す所。</summary>
        public VisualElement TitleDemoView { get; private set; }

        public bool IsTitleVisible => !_title.ClassListContains("hidden") && !_title.ClassListContains("title-overlay--out");

        public void Fade(bool on) => _fade.EnableInClassList("fade--on", on);

        public void ShowPause(bool show)
        {
            _pauseOverlay.EnableInClassList("hidden", !show);
            if (show)
            {
                if (_pauseSummary != null)
                {
                    var area = MapArea;
                    string place = _collect != null ? $"{area.DropName} {_collect.CollectedDrops} / {_collect.TotalDrops}　名所 {_collect.DiscoveredPlaces} / {_collect.TotalPlaces}" : "";
                    // いま、見つけた名所の中にいれば、その名前も
                    var at = _worm != null && _collect != null ? area.Landmarks.Find(l => _collect.IsDiscovered(l.id) && Collectibles.IsInside(l, _worm.HeadPosition)) : null;
                    if (at != null) place = $"いま：{at.name}　" + place;
                    _pauseSummary.text = $"{area.Subtitle}　{place}\n全体の達成度 {CompletionPercent()}%　あそんだ時間 {PlayTimeText(SaveSystem.Data.playTime)}";
                }
                Q<Button>("tutorial-end")?.EnableInClassList("hidden", MapArea != Areas.Tutorial);   // 練習の森だけ
                Q<Button>("resume").Focus();
            }
            OverlayChanged?.Invoke();
        }

        public void TogglePause() => ResumeOrPause();

        void ResumeOrPause()
        {
            if (IsPauseOpen) ResumePressed?.Invoke();
            else ShowPause(true);
        }

        public void ShowMap(bool show)
        {
            if (show != IsMapOpen) AudioManager.Instance?.Page(show);
            _mapOverlay.EnableInClassList("hidden", !show);
            if (show)
            {
                // 開いたときは、いまいるエリアの地図から（拡大はもどす）
                _viewArea = null;
                _bigmap.style.backgroundImage = new StyleBackground(_mapTexture);
                _mapPointers.Clear();
                _mapZoom = 1f;
                _mapOrigin = Vector2.zero;
                RefreshBigMap();
                ApplyMapView();
                Q<Button>("map-close").Focus();
            }
            OverlayChanged?.Invoke();
        }

        public void ToggleMap() => ShowMap(!IsMapOpen);

        public void ShowHowto(bool show)
        {
            if (show) BuildHowtoGrid();
            _howtoOverlay.EnableInClassList("hidden", !show);
            if (show) Q<Button>("howto-close").Focus();
            OverlayChanged?.Invoke();
        }

        public void ShowCredits(bool show)
        {
            if (_creditsOverlay == null) return;
            _creditsOverlay.EnableInClassList("hidden", !show);
            if (show) Q<Button>("credits-close")?.Focus();
            OverlayChanged?.Invoke();
        }

        /// <summary>写真モード：画面の表示をすべて消して、景色だけにする。</summary>
        public void SetPhotoMode(bool on)
        {
            if (!EnsureBound() || _photoMode == on) return;
            _photoMode = on;
            _hud.style.display = on ? DisplayStyle.None : DisplayStyle.Flex;
            _photoHint?.EnableInClassList("hidden", !on);
            _photoBar?.EnableInClassList("hidden", !on);
            if (on) SetPhotoLabels(0, false);
            if (on) EndJoystick();
        }

        void Confirm(string text, Action yes)
        {
            _confirmText.text = text;
            _confirmAction = yes;
            ShowConfirm(true);
        }

        void ShowConfirm(bool show)
        {
            _confirmOverlay.EnableInClassList("hidden", !show);
            if (show) Q<Button>("confirm-no").Focus();
            OverlayChanged?.Invoke();
        }

        public void ShowComplete(bool show, string text) => ShowComplete(show, null, text);

        public void ShowComplete(bool show, string title, string text)
        {
            if (show)
            {
                _completeText.text = text;
                if (!string.IsNullOrEmpty(title)) _completeTitle.text = title;
            }
            _completeOverlay.EnableInClassList("hidden", !show);
            if (show) Q<Button>("complete-close").Focus();
            OverlayChanged?.Invoke();
        }

        public void CloseAllOverlays()
        {
            _mapOverlay.AddToClassList("hidden");
            _pauseOverlay.AddToClassList("hidden");
            _howtoOverlay.AddToClassList("hidden");
            _confirmOverlay.AddToClassList("hidden");
            _completeOverlay.AddToClassList("hidden");
            _collectionOverlay.AddToClassList("hidden");
            _creditsOverlay?.AddToClassList("hidden");
            _tutorialOverlay?.AddToClassList("hidden");
            OverlayChanged?.Invoke();
        }

        /// <summary>Esc/戻るボタン: 一番上のウィンドウを閉じる。閉じるものがなければ false。</summary>
        /// <summary>
        /// 窓の外（うしろのうす暗い所）をタップしたら閉じる。押した所と、はなした所の両方が窓の外のときだけ
        /// （窓の中のスライダーを動かして、外ではなしたときは閉じない）。
        /// </summary>
        void CloseOnBackdrop(VisualElement overlay, Action close)
        {
            if (overlay == null) return;
            bool downOutside = false;
            overlay.RegisterCallback<PointerDownEvent>(e => downOutside = e.target == overlay);
            overlay.RegisterCallback<PointerUpEvent>(e =>
            {
                bool outside = e.target == overlay && downOutside;
                downOutside = false;
                if (!outside || overlay.ClassListContains("hidden")) return;
                close();
                e.StopPropagation();
            });
        }

        public bool Back()
        {
            if (IsTitleSettingsOpen) { ShowSettingsFromTitle(false); return true; }
            if (IsTutorialChoiceOpen) { ShowTutorialChoice(false); return true; }
            if (IsConfirmOpen) { ShowConfirm(false); return true; }
            if (IsCreditsOpen) { ShowCredits(false); return true; }
            if (IsHowtoOpen) { ShowHowto(false); return true; }
            if (IsCollectionOpen) { ShowCollection(false); return true; }
            if (IsMapOpen) { ShowMap(false); return true; }
            if (IsCompleteOpen) { ShowComplete(false, ""); return true; }
            return false;
        }

        // ------------------------------------------------------------------
        // HUD
        // ------------------------------------------------------------------
        public void RefreshCounts(bool instant = false)
        {
            if (_collect == null) return;
            int d = _collect.CollectedDrops;
            int p = _collect.DiscoveredPlaces;
            int c = Creatures.DiscoveredCount;
            _dropCount.text = $"{d} / {_collect.TotalDrops}";
            _placeCount.text = $"{p} / {_collect.TotalPlaces}";
            int rares = Creatures.RareDiscoveredCount;
            _creatureCount.text = rares > 0 ? $"{c} / {SpeciesCatalog.Count} ★{rares}" : $"{c} / {SpeciesCatalog.Count}";
            var area = MapArea;
            string title = SaveSystem.Data.completedAreas.Contains(area.Id) ? "★ " + area.Subtitle : area.Subtitle;
            if (_areaTitle.text != title) _areaTitle.text = title;
            if (!instant)
            {
                if (d != _lastDrops && _lastDrops >= 0) Pop(_dropCount);
                if (p != _lastPlaces && _lastPlaces >= 0) Pop(_placeCount);
                if (c != _lastCreatures && _lastCreatures >= 0) Pop(_creatureCount);
            }
            _lastDrops = d;
            _lastPlaces = p;
            _lastCreatures = c;
        }

        void Pop(VisualElement e)
        {
            e.AddToClassList("obj-count--pop");
            e.schedule.Execute(() => e.RemoveFromClassList("obj-count--pop")).StartingIn(260);
        }

        public void ShowBanner(LandmarkDef lm) => ShowBanner(lm, 0);

        /// <summary>名所を見つけたときの見出し（nearDrops：まわりの、まだ取っていないしずくの数）。</summary>
        public void ShowBanner(LandmarkDef lm, int nearDrops)
        {
            ShowBannerText("新たな場所を発見", lm.name, lm.description + (nearDrops > 0 ? $"\nこのあたりに、しずくが あと {nearDrops} こ" : ""));
            RefreshMarkers();
            RefreshCounts();
        }

        /// <summary>エリアに入ったときの大きな見出し。</summary>
        public void ShowAreaBanner(AreaLayout area)
        {
            // 前にも来たことがあれば、集めた数も出す
            string desc = area.Tagline;
            int drops = Collectibles.CollectedIn(area), places = Collectibles.DiscoveredIn(area);
            if (drops + places > 0)
                desc += SaveSystem.Data.completedAreas.Contains(area.Id)
                    ? "\n★ このエリアはめぐり終えました"
                    : $"\n{area.DropName} {drops} / {area.DropCount}　名所 {places} / {area.Landmarks.Count}　{CreatureSummary(area)}";
            _bannerQueue.Clear();   // 前のエリアの見出しは出さない
            ShowBannerText(area == Areas.Tutorial ? "チュートリアル" : area.DisplayName, area.Subtitle, desc);
        }

        void ShowBannerText(string sub, string title, string desc)
        {
            // 新しい見出しはすぐ出す。いまの見出しが出たばかりなら、あとでもう一度出す
            // （エリアに着いた見出しと名所の発見が重なっても、両方読めるように）
            if (IsBannerVisible && _bannerTitle.text != title && Time.unscaledTime - _bannerShownAt < 1.5f && _bannerQueue.Count < 3)
                _bannerQueue.Enqueue((_bannerSub.text, _bannerTitle.text, _bannerDesc.text));
            _bannerShownAt = Time.unscaledTime;
            _bannerSub.text = sub;
            _bannerTitle.text = title;
            _bannerDesc.text = desc;
            _banner.AddToClassList("banner--show");
            _bannerUntil = Time.unscaledTime + 5f;
        }

        public void Toast(string text) => Toast(text, "icon-drop");

        public void Toast(string text, string iconClass) => Toast(text, iconClass, 2.6f);

        string _lastToastText;
        float _lastToastAt = -9f;
        /// <summary>このプレイで出たおしらせ（あそんだ時間・文。新しい順）。</summary>
        public readonly List<(string when, string text)> ToastHistory = new List<(string, string)>();

        /// <summary>地図・図鑑・メニューでした操作への返事のおしらせ（開いている画面の上にも出す）。</summary>
        public void UiToast(string text, string iconClass) => Toast(text, iconClass, 2.6f, true);

        /// <summary>一度だけ出すヒント（保存して、二度目は出さない）。出したら true。</summary>
        public bool Tip(string id, string text)
        {
            var shown = SaveSystem.Data.tipsShown;
            if (shown.Contains(id) || !EnsureBound()) return false;
            shown.Add(id);
            Toast(text, "icon-book", 5.5f);
            _toasts[_toasts.childCount - 1].AddToClassList("toast--tip");
            return true;
        }

        /// <summary>
        /// おしらせ。overOverlays でなければ、遊んでいる所のできごとのおしらせ（観察・なかよし など）で、
        /// 地図・図鑑・メニューが開いている間はかくす（おしらせの場所は、開いた画面より上にあるので、画面にかぶさってしまう）。
        /// </summary>
        public void Toast(string text, string iconClass, float seconds, bool overOverlays = false)
        {
            // 同じおしらせが、すぐにまた来たら、ふやさない（出ているものを、そのまま）
            if (text == _lastToastText && Time.unscaledTime - _lastToastAt < 2f) return;
            _lastToastText = text;
            _lastToastAt = Time.unscaledTime;
            if (SaveSystem.Settings.longNotices) seconds *= 1.7f;   // ゆっくり読めるように
            // 「きろく」で、あとから見られるように（新しい順に 20 こまで）
            ToastHistory.Insert(0, (PlayTimeText(SaveSystem.Data.playTime), text));
            if (ToastHistory.Count > 20) ToastHistory.RemoveAt(ToastHistory.Count - 1);
            var t = new VisualElement();
            t.AddToClassList("toast");
            if (!overOverlays) t.AddToClassList("toast--world");
            t.pickingMode = PickingMode.Ignore;
            var icon = new VisualElement();
            icon.AddToClassList("icon");
            icon.AddToClassList(iconClass);
            icon.pickingMode = PickingMode.Ignore;
            var l = new Label(text);
            l.AddToClassList("toast-label");
            l.pickingMode = PickingMode.Ignore;
            t.Add(icon);
            t.Add(l);
            _toasts.Add(t);
            t.schedule.Execute(() => t.AddToClassList("toast--show")).StartingIn(20);
            long ms = (long)(seconds * 1000f);
            t.schedule.Execute(() => t.RemoveFromClassList("toast--show")).StartingIn(ms);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn(ms + 500);
            while (_toasts.childCount > 4) _toasts.RemoveAt(0);
        }

        Label _bookBadge;
        int _bookBadgeCount;

        /// <summary>
        /// 図鑑ボタンに、新しいスタンプの数を足す（図鑑を開くと消える）。しぐさを観察したことは、ここでも知らせる
        /// （画面の上のおしらせを消していても、あとで図鑑で見られる）。
        /// </summary>
        public void AddBookBadge(int n)
        {
            if (!EnsureBound() || n <= 0) return;
            var btn = Q<Button>("collection-button");
            if (btn == null) return;
            if (_bookBadge == null)
            {
                _bookBadge = new Label { pickingMode = PickingMode.Ignore };
                _bookBadge.AddToClassList("book-badge");
                btn.Add(_bookBadge);
            }
            _bookBadgeCount += n;
            _bookBadge.text = _bookBadgeCount > 9 ? "9+" : _bookBadgeCount.ToString();
            _bookBadge.style.display = DisplayStyle.Flex;
            // ぽんっと、ふくらむ
            _bookBadge.AddToClassList("book-badge--pop");
            _bookBadge.schedule.Execute(() => _bookBadge.RemoveFromClassList("book-badge--pop")).StartingIn(220);
        }

        /// <summary>いきものを見つけたときのカード。</summary>
        public void ShowCreature(SpeciesDef sp)
        {
            if (!EnsureBound() || sp == null) return;
            AddBookBadge(1);   // 図鑑ボタンに、新しく見つけた数も
            var tex = _assets != null ? _assets.Portrait(sp.id) : null;
            _creatureCardImg.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            // つづけて見つけたときは、カードを最新のいきものにして「ほかに n 種」と書く
            bool burst = IsCreatureCardVisible && Time.unscaledTime - _cardShownAt < 2.5f && _cardSpecies != sp.id;
            _cardExtra = burst ? _cardExtra + 1 : 0;
            _cardShownAt = Time.unscaledTime;
            _creatureCardName.text = sp.name;
            _creatureCardDesc.text = sp.description;
            _cardSpecies = sp.id;
            string sub = sp.IsRare ? "★ レアないきものを見つけた！" : "いきものを見つけた！";
            if (_cardExtra > 0) sub += $"（ほかに {_cardExtra} 種）";
            _creatureCardSub.text = sub;
            _creatureCard.EnableInClassList("creature-card--rare", sp.IsRare);
            _creatureCard.pickingMode = PickingMode.Position;
            _creatureCard.AddToClassList("creature-card--show");
            _creatureUntil = Time.unscaledTime + 5f;
            RefreshCounts();
        }

        void SetPrompt(string key, string text)
        {
            bool show = !string.IsNullOrEmpty(text);
            _prompt.EnableInClassList("prompt--show", show);
            if (!show) return;
            _promptKey.text = key;
            _promptKey.style.display = string.IsNullOrEmpty(key) ? DisplayStyle.None : DisplayStyle.Flex;
            _promptText.text = text;
        }

        string KeyName(string action)
        {
            bool pad = GameInput.UsingGamepad;
            if (_touchMode && !pad)
            {
                switch (action)
                {
                    case "silk": return "糸";
                    case "sprint": return "はやく";
                    case "stand": return "背伸び";
                    case "aim": return "ねらう";
                }
            }
            switch (action)
            {
                case "silk": return pad ? GameInput.PadLabel("A") : "Space";
                case "sprint": return pad ? GameInput.PadLabel("RT") : "Shift";
                case "stand": return pad ? GameInput.PadLabel("Y") : "E";
                case "aim": return pad ? GameInput.PadLabel("LT") : "F（右クリック）";
            }
            return "";
        }

        void SetHelpVisible(bool v)
        {
            _helpVisible = v;
            _help.EnableInClassList("help--hidden", !v);
            _helpHint.style.display = v || _touchMode ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void ToggleHelp()
        {
            SetHelpVisible(!_helpVisible);
            SaveSystem.Settings.showHelp = _helpVisible;
            _helpToggle?.SetValueWithoutNotify(_helpVisible);
            SaveSystem.SaveSettingsSoon();
            _helpTimer = -999f;
        }

        string Device => GameInput.UsingGamepad ? "pad" : (_touchMode ? "touch" : "kb");
        /// <summary>操作説明を作りなおすかどうかの目印（ゲームパッドの種類がかわったときも）。</summary>
        string HelpKey => Device == "pad" ? "pad-" + GameInput.PadStyle : Device;

        /// <summary>いまの操作のしかた（"kb"・"pad"・"touch"）。</summary>
        public string InputDevice => Device;

        // ------------------------------------------------------------------
        // チュートリアル
        // ------------------------------------------------------------------
        /// <summary>はじめから：練習（チュートリアル）をするかを聞く。</summary>
        public void ShowTutorialChoice(bool show)
        {
            if (!EnsureBound() || _tutorialOverlay == null) return;
            _tutorialOverlay.EnableInClassList("hidden", !show);
            if (show) Q<Button>("tutorial-yes").Focus();
            OverlayChanged?.Invoke();
        }

        public bool IsTutorialCardVisible => _tutorial != null && !_tutorial.ClassListContains("hidden");
        /// <summary>カードの見出しと説明（テスト用）。</summary>
        public string TutorialTitle => _tutorialTitle != null ? _tutorialTitle.text : "";
        public string TutorialText => _tutorialText != null ? _tutorialText.text : "";
        public bool IsTutorialStepDone => _tutorialCard != null && _tutorialCard.ClassListContains("tutorial-card--done");

        public void ShowTutorialCard(bool show)
        {
            if (!EnsureBound() || _tutorial == null) return;
            _tutorial.EnableInClassList("hidden", !show);
        }

        /// <summary>カードの、押すボタン（テスト用）。</summary>
        public string[] TutorialKeys => _tutorialKeys != null ? _tutorialKeys.Query<Label>(className: "keycap").ToList().ConvertAll(l => l.text).ToArray() : new string[0];

        /// <summary>
        /// いまの練習をカードに出す：何番目か・見出し・押すボタン（キーの形にならべる）と押すとどうなるか・めあて・ひとこと。
        /// </summary>
        public void SetTutorialStep(int number, int count, string title, string[] keys, string action, string text, string note)
        {
            if (!EnsureBound() || _tutorial == null) return;
            _tutorialCard.RemoveFromClassList("tutorial-card--done");
            _tutorialStep.text = $"チュートリアル {number} / {count}";
            _tutorialTitle.text = title;
            _tutorialText.text = text;
            _tutorialNote.text = note;
            _tutorialNote.style.display = string.IsNullOrEmpty(note) ? DisplayStyle.None : DisplayStyle.Flex;
            _tutorialKeys.Clear();
            if (keys != null)
                for (int i = 0; i < keys.Length; i++)
                {
                    // W A S D はならべるだけ。ほかの組みあわせ（F と右クリック・LB と RB）は「か」でつなぐ
                    if (i > 0 && keys.Length != 4)
                    {
                        var or = new Label("か") { pickingMode = PickingMode.Ignore };
                        or.AddToClassList("tutorial-keys-plus");
                        _tutorialKeys.Add(or);
                    }
                    var k = new Label(keys[i]) { pickingMode = PickingMode.Ignore };
                    k.AddToClassList("keycap");
                    _tutorialKeys.Add(k);
                }
            var act = new Label(string.IsNullOrEmpty(action) ? "" : "… " + action) { pickingMode = PickingMode.Ignore };
            act.AddToClassList("tutorial-keys-action");
            _tutorialKeys.Add(act);
            _tutorialKeys.style.display = keys != null && keys.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>どれだけできたか（0〜1）のバー。null でかくす。</summary>
        public void SetTutorialProgress(float? amount)
        {
            if (!EnsureBound() || _tutorialProgress == null) return;
            _tutorialProgress.style.display = amount.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            if (amount.HasValue) _tutorialProgressFill.style.width = Length.Percent(100f * Mathf.Clamp01(amount.Value));
        }

        /// <summary>押すボタン（画面のボタン：タッチのボタン・右上の地図と図鑑のボタン）を光らせる。null で消す。</summary>
        public void SetTutorialHighlight(string elementName)
        {
            if (!EnsureBound()) return;
            var next = string.IsNullOrEmpty(elementName) ? null : _root.Q(elementName);
            if (next == _tutorialHint) return;
            if (_tutorialHint != null)
            {
                _tutorialHint.RemoveFromClassList("tutorial-hint");
                _tutorialHint.RemoveFromClassList("tutorial-hint--pulse");
            }
            _tutorialHint = next;
            _tutorialHint?.AddToClassList("tutorial-hint");
        }

        /// <summary>光らせているボタンの名前（テスト用）。</summary>
        public string TutorialHighlight => _tutorialHint != null ? _tutorialHint.name : null;

        /// <summary>チュートリアルの行き先（なければ null）。行き先の上に ▼ と名前、しゃくとりむしのそばに、行き先をさす矢印を出す。</summary>
        public Vector3? TutorialTarget { get; set; }
        public string TutorialTargetLabel { get; set; } = "";
        public bool IsTutorialArrowVisible => _tutorialGuide != null && !_tutorialGuide.ClassListContains("hidden") && _tutorialArrow.style.display != DisplayStyle.None;
        public bool IsTutorialMarkVisible => _tutorialGuide != null && !_tutorialGuide.ClassListContains("hidden") && _tutorialMark.style.display != DisplayStyle.None;
        /// <summary>矢印の向き（度。0 = 画面の上 = カメラの前、右まわりがプラス。テスト用）。</summary>
        public float TutorialArrowAngle { get; private set; }

        /// <summary>眠っているしゃくとりむしの「z Z」が出ているか（テスト用）。</summary>
        public bool IsSleepLabelVisible => _wormZzz != null && !_wormZzz.ClassListContains("hidden");

        /// <summary>眠っているしゃくとりむしの頭の上に「z z Z」を、ふわふわと出す。</summary>
        void UpdateSleepLabel(bool playing)
        {
            if (_wormZzz == null) return;
            var cam = Camera.main;
            bool show = playing && _worm != null && _worm.IsSleeping && cam != null && !AnyOverlayOpen && !IsPhotoMode;
            Vector3 top = show ? _worm.HeadPosition + _worm.SurfaceUp * 0.35f : Vector3.zero;
            if (show)
            {
                Vector3 vp = cam.WorldToViewportPoint(top);
                show = vp.z > 0.2f && vp.x > 0.05f && vp.x < 0.95f && vp.y > 0.05f && vp.y < 0.95f;
            }
            _wormZzz.EnableInClassList("hidden", !show);
            if (!show) return;
            Vector2 p = RuntimePanelUtils.CameraTransformWorldToPanel(_root.panel, top, cam);
            float t = Time.unscaledTime;
            // 画面のはし（ノッチ・ホームバーの所も）からは出さない
            Rect safe = SafeRect;
            float zw = _wormZzz.layout.width > 1f ? _wormZzz.layout.width : 72f, zh = _wormZzz.layout.height > 1f ? _wormZzz.layout.height : 38f;
            float left = p.x - 20f + Mathf.Sin(t * 1.3f) * 8f, topY = p.y - 44f - Mathf.Repeat(t * 6f, 12f);
            if (safe.width > zw && safe.height > zh)
            {
                left = Mathf.Clamp(left, safe.xMin, safe.xMax - zw);
                topY = Mathf.Clamp(topY, safe.yMin, safe.yMax - zh);
            }
            _wormZzz.style.left = left;
            _wormZzz.style.top = topY;
            _wormZzz.style.opacity = 0.65f + 0.35f * Mathf.Sin(t * 2f);
        }

        /// <summary>行き先の ▼ と矢印を、毎フレーム、画面の上に置く。押すボタンの光を、ふくらませる。</summary>
        void UpdateTutorialGuide(bool playing)
        {
            if (_tutorialHint != null && Time.unscaledTime > _hintPulseAt)
            {
                _hintPulseAt = Time.unscaledTime + 0.5f;
                _tutorialHint.ToggleInClassList("tutorial-hint--pulse");
            }
            if (_tutorialGuide == null) return;
            var cam = Camera.main;
            bool show = playing && TutorialTarget.HasValue && _worm != null && cam != null && !AnyOverlayOpen && !IsPhotoMode;
            _tutorialGuide.EnableInClassList("hidden", !show);
            if (!show) return;
            var panel = _root.panel;
            var bounds = panel.visualTree.layout;
            float t = Time.unscaledTime;
            Vector3 target = TutorialTarget.Value;
            // 行き先の上の ▼（画面に映っているときだけ）
            Vector3 top = target + Vector3.up * 0.9f;
            Vector3 vp = cam.WorldToViewportPoint(top);
            bool onScreen = vp.z > 0.3f && vp.x > 0.05f && vp.x < 0.95f && vp.y > 0.08f && vp.y < 0.92f;
            _tutorialMark.style.display = onScreen ? DisplayStyle.Flex : DisplayStyle.None;
            Vector2 tip = default;   // ▼ の先
            if (onScreen)
            {
                Vector2 p = RuntimePanelUtils.CameraTransformWorldToPanel(panel, top, cam);
                if (_tutorialMarkLabel.text != TutorialTargetLabel) _tutorialMarkLabel.text = TutorialTargetLabel;
                _tutorialMarkLabel.style.display = string.IsNullOrEmpty(TutorialTargetLabel) ? DisplayStyle.None : DisplayStyle.Flex;
                _tutorialMark.style.left = p.x - 110f;
                _tutorialMark.style.top = p.y - 78f + Mathf.Sin(t * 4f) * 6f;
                tip = p;
            }
            // しゃくとりむしの頭の先の矢印：行き先の方を、上から見た向きでさす（真上 = カメラの前）。
            // 近くまで来たとき・行き先の ▼ と重なるとき（▼ が、もう行き先を示している）は、出さない
            Vector3 d = target - _worm.CenterPosition;
            d.y = 0f;
            Vector3 f = cam.transform.forward, r = cam.transform.right;
            f.y = 0f;
            r.y = 0f;
            bool far = d.magnitude > 2.5f && f.sqrMagnitude > 1e-4f && r.sqrMagnitude > 1e-4f;
            Vector2 pos = default;
            float ang = 0f;
            if (far)
            {
                ang = Mathf.Atan2(Vector3.Dot(d, r.normalized), Vector3.Dot(d, f.normalized)) * Mathf.Rad2Deg;
                Vector2 w = RuntimePanelUtils.CameraTransformWorldToPanel(panel, _worm.HeadPosition, cam);
                float rad = ang * Mathf.Deg2Rad;
                float reach = bounds.height * (0.085f + 0.008f * Mathf.Sin(t * 5f));   // 行き先の方へ、ぴょこぴょこ（画面の大きさに合わせる）
                pos = w + new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad)) * reach;
                pos.x = Mathf.Clamp(pos.x, 40f, Mathf.Max(41f, bounds.width - 40f));
                pos.y = Mathf.Clamp(pos.y, 40f, Mathf.Max(41f, bounds.height - 40f));
                if (onScreen && Vector2.Distance(pos, tip) < bounds.height * 0.11f) far = false;
            }
            _tutorialArrow.style.display = far ? DisplayStyle.Flex : DisplayStyle.None;
            if (!far) return;
            TutorialArrowAngle = ang;
            _tutorialArrow.style.left = pos.x - 40f;
            _tutorialArrow.style.top = pos.y - 40f;
            _tutorialArrow.style.rotate = new Rotate(new Angle(ang, AngleUnit.Degree));
        }

        /// <summary>練習ができた：カードを緑にして「できた！」。</summary>
        public void TutorialStepDone()
        {
            if (!EnsureBound() || _tutorial == null) return;
            _tutorialCard.AddToClassList("tutorial-card--done");
            _tutorialTitle.text = "できた！";
        }

        void BuildHelp()
        {
            string device = Device;
            if (HelpKey == _lastHelpDevice) return;
            _lastHelpDevice = HelpKey;
            _help.Clear();
            (string[] keys, string text)[] rows;
            if (device == "pad")
                rows = new[]
                {
                    (new[] { "L スティック" }, "すすむ"),
                    (new[] { "R スティック" }, "見まわす"),
                    (new[] { "RT" }, "はやく"),
                    (new[] { "Y" }, "背伸び（長押し）"),
                    (new[] { "A" }, "跳ぶ（長押しで高く） / ふちで糸"),
                    (new[] { "LT" }, "糸をねらって発射"),
                    (new[] { "L3" }, "ゆっくり歩き（切りかえ）"),
                    (new[] { "X" }, "図鑑"),
                    (new[] { "View" }, "地図"),
                    (new[] { "Menu" }, "メニュー"),
                };
            else if (device == "touch")
                rows = new[]
                {
                    (new[] { "左側をドラッグ" }, "すすむ"),
                    (new[] { "右側をドラッグ" }, "見まわす"),
                    (new[] { "2本指" }, "ズーム"),
                    (new[] { "ねらう" }, "おして向けて、はなすと糸を発射"),
                };
            else
                rows = new[]
                {
                    (new[] { "W", "A", "S", "D" }, "すすむ"),
                    (new[] { "ドラッグ" }, "見まわす"),
                    (new[] { "ホイール" }, "ズーム"),
                    (new[] { "Shift" }, "はやく"),
                    (new[] { "E" }, "背伸び（長押し）"),
                    (new[] { "Space" }, "跳ぶ（長押しで高く） / ふちで糸"),
                    (new[] { "F" }, "糸をねらって発射（右クリックでも）"),
                    (new[] { "Ctrl" }, "ゆっくり歩き（押している間）"),
                    (new[] { "X" }, "カメラを後ろへ"),
                    (new[] { "B" }, "図鑑"),
                    (new[] { "M" }, "地図"),
                    (new[] { "Esc" }, "メニュー"),
                };
            foreach (var r in rows)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("help-row");
                var keys = new VisualElement { pickingMode = PickingMode.Ignore };
                keys.AddToClassList("help-key");
                foreach (var k in r.keys)
                {
                    var kc = new Label(device == "pad" ? GameInput.PadLabel(k) : k) { pickingMode = PickingMode.Ignore };
                    kc.AddToClassList("keycap");
                    keys.Add(kc);
                }
                var tx = new Label(r.text) { pickingMode = PickingMode.Ignore };
                tx.AddToClassList("help-text");
                row.Add(keys);
                row.Add(tx);
                _help.Add(row);
            }
        }

        void BuildHowtoGrid()
        {
            string device = Device;
            if (HelpKey == _howtoDevice) return;
            _howtoDevice = HelpKey;
            var grid = Q<VisualElement>("howto-grid");
            grid.Clear();
            (string key, string text)[] items;
            if (device == "touch")
                items = new[]
                {
                    ("画面の左側をドラッグ", "すすむ（指の下にスティック）"),
                    ("画面の右側をドラッグ", "見まわす"),
                    ("2本指で広げる", "ズーム"),
                    ("右側をすばやく2回タップ", "カメラを後ろへもどす"),
                    ("はやく", "はやく這う（切り替え）"),
                    ("背伸び", "背伸びして見わたす"),
                    ("糸", "ボタンの字が、いま押すとできることに変わります。平らな所では「ぴょんと とぶ」（長押しでためて、高く）・がけのふちで「糸でぶら下がる」・ぶら下がり中は「長押しでのぼる」・落ちている間は「糸でつかまる」・壁では「はなれる」"),
                    ("糸でねらう", "画面のまん中に糸を発射してたぐる"),
                    ("地図ボタン", "地図・エリア移動（地図は 2 本指で拡大・ドラッグで移動・◎ でいまいる所へ）"),
                    ("本のボタン", "いきもの図鑑・きせかえ"),
                    ("左上の数・場所の名前", "タップで「きろく」・地図"),
                };
            else if (device == "pad")
                items = new[]
                {
                    ("L スティック", "すすむ（カメラの向き基準）"),
                    ("R スティック", "見まわす"),
                    ("LB / RB", "ズーム"),
                    ("RT", "はやく這う"),
                    ("Y（長押し）", "背伸びして見わたす"),
                    ("A", "ぴょんと跳ぶ（長押しでためて、高く）"),
                    ("A（がけのふちで）", "糸を出してぶら下がる"),
                    ("A（長押し）", "ぶら下がり中に糸をのぼる"),
                    ("LT", "糸をねらって発射・たぐり寄せる"),
                    ("R スティック押しこみ", "カメラを後ろへもどす"),
                    ("X", "いきもの図鑑・きせかえ"),
                    ("View", "地図・エリア移動"),
                    ("LB / RB（地図・図鑑）", "となりのエリアの地図・となりのタブへ"),
                    ("B（地図・図鑑）", "とじる"),
                    ("Menu", "メニュー（設定）"),
                };
            else
                items = new[]
                {
                    ("W A S D / 矢印", "すすむ（カメラの向き基準）"),
                    ("マウスでドラッグ", "見まわす"),
                    ("ホイール", "ズーム"),
                    ("Shift", "はやく這う"),
                    ("E（長押し）", "背伸びして見わたす"),
                    ("Space", "ぴょんと跳ぶ（長押しでためて、高く）"),
                    ("Space（がけのふちで）", "糸を出してぶら下がる"),
                    ("Space（長押し）", "ぶら下がり中に糸をのぼる"),
                    ("Space（壁で）", "はなれて落ちる（落ちる途中でもう一度で糸）"),
                    ("F / 右クリック", "糸をねらって発射・たぐり寄せる"),
                    ("X / 中ボタン", "カメラを後ろへもどす"),
                    ("B", "いきもの図鑑・きせかえ"),
                    ("M", "地図・エリア移動"),
                    ("H", "操作説明の表示切り替え"),
                    ("F2", "写真モード（表示を消して景色を見る）。Enter でとる・B でいろ・E でむしをかくす"),
                    ("PageUp / PageDown", "地図：となりのエリアの地図へ　図鑑：となりのタブへ"),
                    ("＋ / －", "地図の拡大・縮小（ホイールや、ドラッグでも）"),
                    ("Esc", "メニュー（設定）"),
                };
            foreach (var it in items)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("howto-item");
                var k = new Label(device == "pad" ? GameInput.PadLabel(it.key) : it.key) { pickingMode = PickingMode.Ignore };
                k.AddToClassList("keycap");
                var t = new Label(it.text) { pickingMode = PickingMode.Ignore };
                t.AddToClassList("howto-item-text");
                row.Add(k);
                row.Add(t);
                grid.Add(row);
            }
        }

        // ------------------------------------------------------------------
        // コレクション（図鑑・きせかえ・きろく）
        // ------------------------------------------------------------------
        public void ShowCollection(bool show, string tab = null)
        {
            if (show != IsCollectionOpen) AudioManager.Instance?.Page(show);
            if (show)
            {
                // 図鑑を開いたら、図鑑ボタンの数を消す
                _bookBadgeCount = 0;
                if (_bookBadge != null) _bookBadge.style.display = DisplayStyle.None;
                SelectTab(tab ?? _tab);
                _tabs[_tab].Focus();
                // まだ図鑑で見ていない（NEW の）いきものがいれば、いちばんあとに見つけたもののカードまでスクロールする
                // （えらぶと「見た」ことになるので、えらぶのは、カードを押したとき）
                if (_tab == "zukan")
                {
                    var found = SaveSystem.Data.creatures;
                    for (int i = found.Count - 1; i >= 0; i--)
                        if (_zukanCards.TryGetValue(found[i], out var nc) && !SaveSystem.Data.seenCreatures.Contains(found[i]))
                        {
                            ZukanScrolledTo = found[i];
                            var sv = _zukanGrid as ScrollView;
                            sv?.schedule.Execute(() => { if (nc.panel != null) sv.ScrollTo(nc); }).StartingIn(30);
                            break;
                        }
                }
                // メニューから開いたときは、メニューの前面に出す
                if (_collectionOverlay.parent == _pauseOverlay.parent
                    && _collectionOverlay.parent.IndexOf(_collectionOverlay) < _collectionOverlay.parent.IndexOf(_pauseOverlay))
                    _collectionOverlay.PlaceInFront(_pauseOverlay);
            }
            _collectionOverlay.EnableInClassList("hidden", !show);
            OverlayChanged?.Invoke();
        }

        public void ToggleCollection() => ShowCollection(!IsCollectionOpen);

        static readonly string[] TabOrder = { "zukan", "skin", "record" };

        /// <summary>図鑑・きせかえ・きろくのタブを、となりへ（PageUp・PageDown・LB・RB）。</summary>
        public void CycleCollectionTab(int step)
        {
            int i = Mathf.Max(0, Array.IndexOf(TabOrder, _tab));
            AudioManager.Instance?.Click();
            SelectTab(TabOrder[(i + step + TabOrder.Length) % TabOrder.Length]);
            if (_tabs.TryGetValue(_tab, out var b)) b.Focus();
        }

        /// <summary>いまの図鑑のタブ（"zukan"・"skin"・"record"）。</summary>
        public string CollectionTab => _tab;

        public void SelectTab(string tab)
        {
            if (!_pages.ContainsKey(tab)) tab = "zukan";
            _tab = tab;
            foreach (var kv in _tabs) kv.Value.EnableInClassList("tab--on", kv.Key == tab);
            foreach (var kv in _pages) kv.Value.EnableInClassList("hidden", kv.Key != tab);
            if (tab == "zukan") BuildZukan();
            else if (tab == "skin") BuildSkins();
            else BuildRecords();
        }

        Texture2D Portrait(string id) => _assets != null ? _assets.Portrait(id) : null;

        void BuildZukan()
        {
            _zukanGrid.Clear();
            _zukanCards.Clear();
            // すみかでしぼりこむ
            var filters = new VisualElement();
            filters.AddToClassList("zukan-filters");
            if (!string.IsNullOrEmpty(_zukanFilter) && _zukanFilter != Unfound && !AreaNames.Known(AreaNames.ByName(_zukanFilter))) _zukanFilter = "";
            foreach (var (label, key) in new[] { ("すべて", ""), ("まだ", Unfound), ("森", "森"), ("川辺", "川辺"), ("公園", "公園"), ("山", "山"), ("山小屋", "山小屋"), ("海岸", "海岸"), ("神社", "神社"), ("夜の森", "夜の森"), ("クリスマス村", "クリスマス村") })
            {
                // まだ行ったことがないエリアは、名前を出さず、えらべない
                bool locked = key != "" && key != Unfound && !AreaNames.Known(AreaNames.ByName(key));
                // そのしぼりこみの、見つけた数 / いる数（「まだ」は、のこりの数）
                var inKey = SpeciesCatalog.Regular.Where(s => key == "" || key == Unfound || LivesIn(s, key)).ToList();
                int found = inKey.Count(s => Creatures.IsDiscovered(s.id));
                string count = key == Unfound ? $" {inKey.Count - found}" : $" {found}/{inKey.Count}";
                var chip = new Button { text = locked ? AreaNames.Unknown : label + count };
                chip.AddToClassList("chip");
                chip.AddToClassList("zukan-filter");
                chip.EnableInClassList("zukan-filter--locked", locked);
                chip.SetEnabled(!locked);
                chip.EnableInClassList("chip--on", _zukanFilter == key);
                string k = key;
                chip.clicked += () =>
                {
                    AudioManager.Instance?.Click();
                    SetZukanFilter(k);
                };
                filters.Add(chip);
            }
            _zukanGrid.Add(filters);
            int left = SpeciesCatalog.Count - Creatures.DiscoveredCount;
            if (left > 0 && left <= 5)
            {
                var near = new Label($"あと {left} 種で、図鑑がうまります！") { pickingMode = PickingMode.Ignore };
                near.AddToClassList("zukan-section");
                _zukanGrid.Add(near);
            }
            void AddCard(SpeciesDef sp)
            {
                bool known = Creatures.IsDiscovered(sp.id);
                if (_zukanFilter == Unfound) { if (known) return; }
                else if (!string.IsNullOrEmpty(_zukanFilter) && !LivesIn(sp, _zukanFilter)) return;
                var card = new Button();
                card.AddToClassList("zukan-card");
                card.EnableInClassList("zukan-card--rare", sp.IsRare);
                var img = new VisualElement { pickingMode = PickingMode.Ignore };
                img.AddToClassList("zukan-card-img");
                var tex = Portrait(sp.id);
                if (tex != null) img.style.backgroundImage = new StyleBackground(tex);
                img.EnableInClassList("zukan-card-img--unknown", !known);
                var name = new Label(known ? sp.name : "？？？") { pickingMode = PickingMode.Ignore };
                name.AddToClassList("zukan-card-name");
                card.Add(img);
                card.Add(name);
                if (known)
                {
                    // なかよしの★と、しぐさをぜんぶ観察した金のわく
                    int lv = Friends.Level(sp.id);
                    if (lv > 0)
                    {
                        var fb = new Label("★" + lv) { pickingMode = PickingMode.Ignore };
                        fb.AddToClassList("zukan-card-friend");
                        card.Add(fb);
                    }
                    card.EnableInClassList("zukan-card--master", Friends.FullyObserved(sp.id));
                    // しぐさの観察：見た数を、小さな点で（●●○。NEW の印が出ている間は、同じ場所なので出さない）
                    int all = Friends.BehaviorsOf(sp.id).Length, seen = Friends.SeenCount(sp.id);
                    if (all > 0 && SaveSystem.Data.seenCreatures.Contains(sp.id))
                    {
                        var st = new Label(new string('●', seen) + new string('○', all - seen)) { pickingMode = PickingMode.Ignore };
                        st.AddToClassList("zukan-card-stamps");
                        card.Add(st);
                    }
                }
                if (known && !SaveSystem.Data.seenCreatures.Contains(sp.id))
                {
                    var nw = new Label("NEW") { pickingMode = PickingMode.Ignore };
                    nw.AddToClassList("zukan-new");
                    card.Add(nw);
                }
                string id = sp.id;
                card.clicked += () =>
                {
                    // 見つけたいきものをえらぶと、その声（鳴くいきもの）。鳴かないいきものは、いつもの音
                    if (!(Creatures.IsDiscovered(id) && AudioManager.Instance != null && AudioManager.Instance.CallOf(id, 0.5f))) AudioManager.Instance?.Click();
                    SelectSpecies(id);
                };
                // キーボードの矢印・ゲームパッドの十字キーで動かしたときも、そのいきものを見せる
                card.RegisterCallback<FocusInEvent>(e => { if (_selectedSpecies != id) SelectSpecies(id); });
                _zukanGrid.Add(card);
                _zukanCards[sp.id] = card;
            }
            foreach (var sp in SpeciesCatalog.Regular) AddCard(sp);
            var head = new Label($"めったに会えない いきもの（{Creatures.RareDiscoveredCount} / {SpeciesCatalog.RareCount}）") { pickingMode = PickingMode.Ignore };
            head.AddToClassList("zukan-section");
            _zukanGrid.Add(head);
            foreach (var sp in SpeciesCatalog.Rares) AddCard(sp);
            if (_selectedSpecies == null || SpeciesCatalog.Get(_selectedSpecies) == null || !_zukanCards.ContainsKey(_selectedSpecies))
            {
                var first = SpeciesCatalog.All.FirstOrDefault(s => _zukanCards.ContainsKey(s.id) && Creatures.IsDiscovered(s.id))
                            ?? SpeciesCatalog.All.FirstOrDefault(s => _zukanCards.ContainsKey(s.id)) ?? SpeciesCatalog.All[0];
                _selectedSpecies = first.id;
            }
            SelectSpecies(_selectedSpecies);
        }

        /// <summary>図鑑を開いたときに、スクロールして見せた NEW のいきもの（テスト用）。</summary>
        public string ZukanScrolledTo { get; private set; }

        /// <summary>図鑑にならんでいるカードのいきもの（テスト用）。</summary>
        public List<string> ZukanCardIds => _zukanCards.Keys.ToList();

        /// <summary>図鑑の「まだ」しぼりこみ（まだ見つけていないいきものだけ）。</summary>
        public const string Unfound = "?";

        /// <summary>図鑑をすみかでしぼりこむ（"" = すべて、Unfound = まだ見つけていない）。</summary>
        public void SetZukanFilter(string key)
        {
            _zukanFilter = key ?? "";
            SaveSystem.Settings.zukanFilter = _zukanFilter;   // つぎに開いたときも、同じしぼりこみ
            SaveSystem.SaveSettingsSoon();
            BuildZukan();
        }

        /// <summary>図鑑のすみかの地図に出ている印の数（テスト用）。</summary>
        public int HabitatDotCount => _zukanHabitat != null ? _zukanHabitat.Query(className: "zukan-habitat-dot").ToList().Count : 0;
        public string ZukanHabitatText => _zukanArea != null ? _zukanArea.text : "";
        /// <summary>図鑑のすみかの地図に出しているエリアの名前（地図を出していなければ空。テスト用）。</summary>
        public string ZukanHabitatArea => _zukanHabitat != null && _zukanHabitat.style.display != DisplayStyle.None && _zukanHabitatTitle != null ? _zukanHabitatTitle.text : "";

        /// <summary>
        /// すみかの地図：いまいるエリアにすんでいれば、このエリアの地図。いなければ、すんでいるエリアの地図
        /// （行ったことのあるエリアの、すみかの記録から）に、すみかの場所の印をつける。
        /// </summary>
        void ShowHabitatMap(string id, bool known)
        {
            if (_zukanHabitat == null) return;
            _zukanHabitat.Clear();
            var here = _collect != null ? _collect.Area : Areas.Current;
            var all = known ? Habitats.Of(id) : new System.Collections.Generic.List<HabitatSpot>();
            AreaLayout area = null;
            if (all.Exists(h => h.area == here.Id)) area = here;
            else
                foreach (var a in Areas.All)
                    if (all.Exists(h => h.area == a.Id)) { area = a; break; }
            var spots = area != null ? all.FindAll(h => h.area == area.Id) : new System.Collections.Generic.List<HabitatSpot>();
            Texture2D tex = area == here ? _mapTexture : area != null ? MapProvider?.Invoke(area) : null;
            bool show = spots.Count > 0 && tex != null;
            _zukanHabitat.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (_zukanHabitatTitle != null)
            {
                _zukanHabitatTitle.text = show ? area.DisplayName + "の地図" : "";
                // 長い名前（クリスマス村）は、少し小さな字で 1 行に
                _zukanHabitatTitle.style.fontSize = show && area.DisplayName.Length >= 6 ? new StyleLength(13f) : new StyleLength(StyleKeyword.Null);
                _zukanHabitatTitle.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!show) return;
            _zukanHabitat.style.backgroundImage = new StyleBackground(tex);
            const float size = 150f;
            float w = _zukanHabitat.resolvedStyle.width > 1f && !float.IsNaN(_zukanHabitat.resolvedStyle.width) ? _zukanHabitat.resolvedStyle.width : size;
            foreach (var h in spots)
            {
                Vector2 uv = WorldToMap(new Vector3(h.position.x, 0f, h.position.y));
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("zukan-habitat-dot");
                dot.style.left = new Length(uv.x * 100f, LengthUnit.Percent);
                dot.style.top = new Length(uv.y * 100f, LengthUnit.Percent);
                dot.style.marginLeft = -7f;
                dot.style.marginTop = -7f;
                _zukanHabitat.Add(dot);
            }
            // いまいる場所（このエリアの地図のときだけ）
            if (_worm != null && area == here)
            {
                Vector2 me = WorldToMap(_worm.CenterPosition);
                var mark = new VisualElement { pickingMode = PickingMode.Ignore };
                mark.AddToClassList("zukan-habitat-here");
                mark.style.left = new Length(me.x * 100f, LengthUnit.Percent);
                mark.style.top = new Length(me.y * 100f, LengthUnit.Percent);
                mark.style.marginLeft = -5f;
                mark.style.marginTop = -5f;
                _zukanHabitat.Add(mark);
            }
        }

        public bool HasNewBadge(string id) => _zukanCards.TryGetValue(id, out var c) && c.Q<Label>(className: "zukan-new") != null;

        /// <summary>図鑑で、そのいきものを見せる（覚えているしぼりこみでカードが出ていなければ、「すべて」にもどしてから）。</summary>
        public void ShowSpecies(string id)
        {
            if (!_zukanCards.ContainsKey(id) && !string.IsNullOrEmpty(_zukanFilter))
            {
                _selectedSpecies = id;
                SetZukanFilter("");
                return;
            }
            SelectSpecies(id);
        }

        public void SelectSpecies(string id)
        {
            var sp = SpeciesCatalog.Get(id);
            if (sp == null) return;

            _selectedSpecies = id;
            foreach (var kv in _zukanCards) kv.Value.EnableInClassList("zukan-card--selected", kv.Key == id);
            bool known = Creatures.IsDiscovered(id);
            var tex = Portrait(id);
            _zukanImg.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            _zukanImg.EnableInClassList("zukan-card-img--unknown", !known);
            _zukanName.text = known ? sp.name : "？？？";
            if (known && !SaveSystem.Data.seenCreatures.Contains(id))
            {
                // 図鑑で見たら NEW を消す
                SaveSystem.Data.seenCreatures.Add(id);
                if (_zukanCards.TryGetValue(id, out var card)) card.Q<Label>(className: "zukan-new")?.RemoveFromHierarchy();
            }
            // すみか：見つけたいきものは、どの名所のまわりにいるかと、地図の上の場所を見せる
            // まだ行ったことがないエリアの名前は出さない
            _zukanArea.text = "すみか：" + (known ? Habitats.Describe(id) : AreaNames.Label(sp.areaLabel));
            _zukanDesc.text = known ? AreaNames.Mask(sp.description) : "ヒント：" + AreaNames.Mask(sp.hint);
            ShowFriendNotes(id, known);
            ShowHabitatMap(id, known);
            ShowHabitatTravel(id, known);
            if (_zukanDetail != null) _zukanDetail.scrollOffset = Vector2.zero;   // ほかのいきものをえらんだら、上から
        }

        /// <summary>図鑑の、もう一度会うとわかること（なかよし・すきなもの・ひみつ・しぐさ・大きさ）。</summary>
        void ShowFriendNotes(string id, bool known)
        {
            if (_zukanFriend == null) return;
            _zukanFriend.Clear();
            _zukanFriend.style.display = known ? DisplayStyle.Flex : DisplayStyle.None;
            if (!known) return;
            void Line(string text, string cls, bool locked = false)
            {
                var l = new Label(text) { pickingMode = PickingMode.Ignore };
                l.AddToClassList(cls);
                if (locked) l.AddToClassList("zukan-friend-line--locked");
                _zukanFriend.Add(l);
            }
            int lv = Friends.Level(id);
            Line($"なかよし　{Friends.Stars(lv)}", "zukan-friend-stars");
            if (lv < Friends.MaxFriend) Line("しずかに近づくと、あいさつしてくれる。会うたびに、なかよしになれる", "zukan-friend-line", true);
            Line(lv >= Friends.LikesAt ? "すきなもの：" + Friends.Likes(id) : "すきなもの：？（なかよし ★1 で）", "zukan-friend-line", lv < Friends.LikesAt);
            Line(lv >= Friends.SecretAt ? "ひみつ：" + Friends.Secret(id) : "ひみつ：？（なかよし ★3 で）", "zukan-friend-line", lv < Friends.SecretAt);
            var sp = SpeciesCatalog.Get(id);
            if (sp != null && (sp.kind == MobKind.Flutter || sp.kind == MobKind.Hover))
                Line(lv >= Friends.GuideAt ? "なかよし ★2：しずくのある方へ、あんないしてくれる" : "なかよし ★2 で：あんないしてくれる…？", "zukan-friend-line", lv < Friends.GuideAt);
            var bs = Friends.BehaviorsOf(id);
            Line($"しぐさの観察（{Friends.SeenCount(id)} / {bs.Length}）", "zukan-friend-head");
            var stamps = new VisualElement { pickingMode = PickingMode.Ignore };
            stamps.AddToClassList("zukan-stamps");
            for (int i = 0; i < bs.Length; i++)
            {
                bool seen = Friends.HasSeen(id, bs[i].key);
                string text = seen ? bs[i].label : i == bs.Length - 1 ? "？？？（とっておき）" : "？？？";
                var s = new Label(text) { pickingMode = PickingMode.Ignore };
                s.AddToClassList("zukan-stamp");
                s.AddToClassList(seen ? "zukan-stamp--on" : "zukan-stamp--off");
                stamps.Add(s);
            }
            _zukanFriend.Add(stamps);
            var note = Friends.Find(id);
            if (note != null && note.bigMm > 0f)
                Line(Mathf.Abs(note.bigMm - note.smallMm) < 0.05f
                    ? $"大きさ：{Friends.FormatSize(note.bigMm)}（会うたびに、はかる）"
                    : $"大きさ：いちばん大きい {Friends.FormatSize(note.bigMm)}　／　いちばん小さい {Friends.FormatSize(note.smallMm)}", "zukan-friend-line");
            else Line("大きさ：まだはかっていない（近くで会うと、はかる）", "zukan-friend-line", true);
        }

        /// <summary>図鑑の、もう一度会うとわかることの文（テスト用）。</summary>
        public string ZukanFriendText
        {
            get
            {
                if (_zukanFriend == null) return "";
                var sb = new System.Text.StringBuilder();
                foreach (var l in _zukanFriend.Query<Label>().ToList()) sb.AppendLine(l.text);
                return sb.ToString();
            }
        }

        /// <summary>図鑑の「すみかのそばの名所へ」ボタンの数（テスト用）。</summary>
        public int HabitatTravelCount => _zukanGo != null ? _zukanGo.Query<Button>().ToList().Count : 0;

        /// <summary>図鑑の「すみかのそばの名所へ」ボタンを押す（テスト用）。</summary>
        public bool PressHabitatTravel(int index)
        {
            var list = _zukanGo != null ? _zukanGo.Query<Button>().ToList() : null;
            if (list == null || index < 0 || index >= list.Count) return false;
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = list[index];
                list[index].SendEvent(e);
            }
            return true;
        }

        /// <summary>
        /// すみかのそばの名所のうち、見つけた名所へ移動するボタン（いまいるエリアの名所を先に、3 つまで）。
        /// ほかのエリアの名所は、行ったことのあるエリアなら、そのまま移動できる。
        /// </summary>
        void ShowHabitatTravel(string id, bool known)
        {
            if (_zukanGo == null) return;
            _zukanGo.Clear();
            if (!known) return;
            var here = _collect != null ? _collect.Area : Areas.Current;
            var marks = new System.Collections.Generic.List<(LandmarkDef lm, AreaLayout area)>();
            bool anyNear = false;
            foreach (var h in Habitats.Of(id))
            {
                if (string.IsNullOrEmpty(h.landmark)) continue;
                var area = Areas.Get(h.area);
                if (area == null || area.Id != h.area) continue;
                var lm = area.Landmarks.Find(l => l.name == h.landmark);
                if (lm == null || marks.Exists(m => m.lm.id == lm.id)) continue;
                anyNear = true;
                if (!SaveSystem.Data.places.Contains(lm.id)) continue;
                if (area != here && !SaveSystem.Data.visited.Contains(area.Id)) continue;
                marks.Add((lm, area));
            }
            marks.Sort((a, b) => (a.area == here ? 0 : 1).CompareTo(b.area == here ? 0 : 1));
            for (int i = 0; i < marks.Count && i < 3; i++)
            {
                var (lm, area) = marks[i];
                var b = new Button { text = (area == here ? "" : area.DisplayName + "の") + "「" + lm.name + "」へ" };
                b.AddToClassList("chip");
                int lmId = lm.id;
                b.clicked += () =>
                {
                    AudioManager.Instance?.Click();
                    LandmarkTravelRequested?.Invoke(lmId);
                };
                _zukanGo.Add(b);
            }
            if (marks.Count == 0 && anyNear)
            {
                var hint = new Label("そばの名所を見つけると、ここからすぐ行けます") { pickingMode = PickingMode.Ignore };
                hint.AddToClassList("zukan-go-hint");
                _zukanGo.Add(hint);
            }
        }

        /// <summary>きせかえの画面：いろ・ぼうし・めがねの 3 つの見出しに分けて、カード（絵・名前・解放の条件）をならべる。</summary>
        void BuildSkins()
        {
            _skinGrid.Clear();
            var st = ProgressStats.FromSave();
            // いちばん上に、つぎに使えるようになりそうなきせかえ
            string next = NextSkinText().Trim('\n');
            if (next.Length > 0)
            {
                var nl = new Label(next) { name = "skin-next", pickingMode = PickingMode.Ignore };
                nl.AddToClassList("skin-next");
                _skinGrid.Add(nl);
            }
            foreach (var (kind, title) in new[] { (WearKind.Color, "いろ"), (WearKind.Hat, "ぼうし"), (WearKind.Glasses, "めがね") })
            {
                var head = new Label(title) { pickingMode = PickingMode.Ignore };
                head.AddToClassList("skin-section");
                _skinGrid.Add(head);
                foreach (var skin in Skins.OfKind(kind)) _skinGrid.Add(SkinCard(skin, st));
            }
        }

        /// <summary>メニューに出す、つぎに使えるようになりそうなきせかえ（足りない割合がいちばん小さいもの）。</summary>
        public static string NextSkinText()
        {
            var st = ProgressStats.FromSave();
            SkinDef best = null;
            float bestK = -1f;
            foreach (var s in Skins.All)
            {
                if (s.needAll || Skins.IsUnlocked(s, st)) continue;
                float k = 1f;
                foreach (var (have, need) in new[] { (st.drops, s.needDrops), (st.places, s.needPlaces), (st.species, s.needSpecies), (st.observed, s.needObserved), (st.bestFriends, s.needFriends) })
                    if (need > 0) k = Mathf.Min(k, (float)have / need);
                if (k > bestK) { bestK = k; best = s; }
            }
            return best == null ? "" : $"\nつぎのきせかえ：{best.condition}{SkinProgress(best, st)}";
        }

        /// <summary>まだ使えないきせかえの、いまの数（「（いま 12 / 30）」。足りないものの 1 つめ）。</summary>
        public static string SkinProgress(SkinDef s, ProgressStats st)
        {
            if (s.needAll)
            {
                int got = st.drops + st.places + st.species, all = Areas.TotalDrops + Areas.TotalLandmarks + SpeciesCatalog.Count;
                return $"（いま {100 * Mathf.Min(got, all) / Mathf.Max(1, all)}%）";
            }
            foreach (var (have, need) in new[] { (st.drops, s.needDrops), (st.places, s.needPlaces), (st.species, s.needSpecies), (st.observed, s.needObserved), (st.bestFriends, s.needFriends) })
                if (have < need) return $"（いま {have} / {need}）";
            return "";
        }

        /// <summary>そのきせかえを、いま身につけているか。</summary>
        static bool Wearing(SkinDef s)
        {
            var d = SaveSystem.Data;
            return s.kind == WearKind.Hat ? d.hat == s.id : s.kind == WearKind.Glasses ? d.glasses == s.id : Skins.Get(d.skin).id == s.id;
        }

        VisualElement SkinCard(SkinDef skin, ProgressStats st)
        {
            bool open = Skins.IsUnlocked(skin, st);
            bool on = Wearing(skin);
            var card = new Button();
            card.AddToClassList("skin-card");
            card.EnableInClassList("skin-card--on", on);
            card.EnableInClassList("skin-card--locked", !open);
            var sw = new VisualElement { pickingMode = PickingMode.Ignore };
            sw.AddToClassList("skin-swatch");
            Texture2D icon = open && _assets != null ? _assets.Portrait(skin.Icon) : null;
            if (icon != null)
            {
                // いろは Ω の字の全身、ぼうし・めがねは頭のアップの絵
                sw.AddToClassList("skin-swatch--icon");
                sw.style.backgroundImage = new StyleBackground(icon);
            }
            else sw.style.backgroundColor = open ? skin.swatch : new Color(0.62f, 0.58f, 0.52f);
            if (!open)
            {
                var lockIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                lockIcon.AddToClassList("icon");
                lockIcon.AddToClassList("icon-lock");
                lockIcon.style.alignSelf = Align.Center;
                lockIcon.style.marginTop = 18;
                sw.Add(lockIcon);
            }
            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            text.AddToClassList("skin-text");
            var nm = new Label(open ? skin.name : "？？？") { pickingMode = PickingMode.Ignore };
            nm.AddToClassList("skin-name");
            string how = skin.kind == WearKind.Hat ? (on ? "かぶっている（タップではずす）" : "タップしてかぶる")
                : skin.kind == WearKind.Glasses ? (on ? "かけている（タップではずす）" : "タップしてかける")
                : on ? "きがえ中" : "タップしてきがえる";
            var cond = new Label(open ? how : skin.condition + SkinProgress(skin, st)) { pickingMode = PickingMode.Ignore };
            cond.AddToClassList("skin-cond");
            text.Add(nm);
            text.Add(cond);
            card.Add(sw);
            card.Add(text);
            string id = skin.id;
            card.clicked += () =>
            {
                var def = Skins.Find(id);
                if (def == null || !Skins.IsUnlocked(def, ProgressStats.FromSave()))
                {
                    AudioManager.Instance?.Click();
                    return;
                }
                SelectSkin(id);
            };
            return card;
        }

        /// <summary>
        /// きせかえを選ぶ（解放済みのときだけ）。いろは 1 つをえらぶ。ぼうし・めがねは、もう一度えらぶと外す。
        /// </summary>
        public bool SelectSkin(string id)
        {
            var skin = Skins.Find(id);
            if (skin == null || !Skins.IsUnlocked(skin, ProgressStats.FromSave())) return false;
            AudioManager.Instance?.Unlock();
            var d = SaveSystem.Data;
            switch (skin.kind)
            {
                case WearKind.Hat: d.hat = d.hat == id ? "" : id; break;
                case WearKind.Glasses: d.glasses = d.glasses == id ? "" : id; break;
                default: d.skin = id; break;
            }
            SaveSystem.Save();
            SkinSelected?.Invoke(id);
            if (_tab == "skin" && IsCollectionOpen) BuildSkins();
            return true;
        }

        void BuildRecords()
        {
            _recordList.Clear();
            var d = SaveSystem.Data;
            int t = Mathf.Max(0, ShakuMath.FloorToIntSafe(d.playTime));
            AddRecord("全体の達成度", $"{CompletionPercent()}%");
            AddRecord("あそんだ時間", PlayTimeText(d.playTime));
            foreach (var area in Areas.All)
            {
                // まだ行ったことがないエリアは、名前を「？？？」に
                string name = AreaNames.Name(area);
                int got = Collectibles.CollectedIn(area) + Collectibles.DiscoveredIn(area);
                int all = area.DropCount + area.Landmarks.Count;
                AddRecord(name + "の達成度", $"{(all > 0 ? 100 * got / all : 0)}%" + (d.completedAreas.Contains(area.Id) ? " ★" : ""));
                AddRecord(AreaNames.Known(area) ? area.DropName : AreaNames.Unknown + "のしずく", $"{Collectibles.CollectedIn(area)} / {area.DropCount}");
                AddRecord(name + "の名所", $"{Collectibles.DiscoveredIn(area)} / {area.Landmarks.Count}");
                var lives = SpeciesCatalog.Regular.Where(s => LivesIn(s, area.DisplayName)).ToList();
                if (lives.Count > 0) AddRecord(name + "のいきもの", $"{lives.Count(s => Creatures.IsDiscovered(s.id))} / {lives.Count}");
            }
            AddRecord("見つけたいきもの", $"{Creatures.DiscoveredCount} / {SpeciesCatalog.Count}");
            if (d.creatures.Count > 0)
            {
                var latest = SpeciesCatalog.Get(d.creatures[d.creatures.Count - 1]);
                if (latest != null) AddRecord("さいごに見つけたいきもの", latest.name);
                var best = d.creatures.Select(SpeciesCatalog.Get).Where(s => s != null).OrderByDescending(s => Friends.Level(s.id)).FirstOrDefault();
                if (best != null && Friends.Level(best.id) > 0) AddRecord("いちばんなかよしのいきもの", $"{best.name}（{Friends.Stars(Friends.Level(best.id))}）");
            }
            AddRecord("レアないきもの", $"{Creatures.RareDiscoveredCount} / {SpeciesCatalog.RareCount}");
            AddRecord("観察したしぐさ", $"{Friends.TotalObserved} / {SpeciesCatalog.All.Sum(s => Friends.BehaviorsOf(s.id).Length)}");
            AddRecord("なかよし ★5 のいきもの", $"{Friends.BestFriendCount} しゅ");
            AddRecord("歩いた歩数", $"{d.steps:N0} 歩");
            // 1 歩で、だいたい体長の半分（1 体長 = 2.5 cm）
            float meters = d.steps * ShakuConst.BodyLength * 0.5f * 0.025f;
            AddRecord("歩いたきょり", meters >= 1f ? $"約 {meters:0.0} m" : $"約 {meters * 100f:0} cm");
            AddRecord("糸を使った回数", $"{d.silkUses} 回");
            AddRecord("落ちた回数", $"{d.falls} 回");
            AddRecord("泳いだ回数", $"{d.swims} 回");
            AddRecord("とった写真", $"{d.photos} まい");
            AddRecord("地図や図鑑で移動した回数", $"{d.travels} 回");
            AddRecord("「動けなくなったら」を使った回数", $"{d.rescues} 回");
            if (!string.IsNullOrEmpty(d.firstDay)) AddRecord("はじめて遊んだ日", d.firstDay.Replace('-', '/'));
            if (d.playDays > 0) AddRecord("遊んだ日", $"{d.playDays} 日");
            AddRecord("いちばん高く登った", d.highest > 0f ? $"{d.highest:F1} 体長（約 {d.highest * 2.5f:F0} cm）" : "まだ");
            var st = ProgressStats.FromSave();
            AddRecord("きせかえ", $"{Skins.All.Count(s => Skins.IsUnlocked(s, st))} / {Skins.All.Count}");
            string done = string.Join("・", Areas.All.Where(a => d.completedAreas.Contains(a.Id)).Select(a => a.DisplayName));
            AddRecord("めぐり終えたエリア", string.IsNullOrEmpty(done) ? "まだ" : done);
            // さいきんのおしらせ（見のがしたものも、あとで読める）
            if (ToastHistory.Count > 0)
            {
                var head = new Label("さいきんのおしらせ") { pickingMode = PickingMode.Ignore };
                head.AddToClassList("record-head");
                _recordList.Add(head);
                foreach (var (when, text) in ToastHistory.Take(10)) AddRecord(text, when);
            }
            // 記録のひかえ：ファイルに書き出す・読みこむ（ブラウザを変えたり、データが消えたりしても、つづけられる）
            var io = new VisualElement { name = "record-io" };
            io.AddToClassList("record-io");
            var ex = new Button { text = "記録をファイルに書き出す", name = "save-export" };
            ex.AddToClassList("btn");
            ex.AddToClassList("btn-small");
            ex.clicked += () => { AudioManager.Instance?.Click(); ExportSaveRequested?.Invoke(); };
            var im = new Button { text = "ファイルから読みこむ", name = "save-import" };
            im.AddToClassList("btn");
            im.AddToClassList("btn-small");
            im.clicked += () =>
            {
                AudioManager.Instance?.Click();
                Confirm("記録のファイルを読みこむと、いまの記録とおきかわります。読みこみますか？", () => ImportSaveRequested?.Invoke());
            };
            io.Add(ex);
            io.Add(im);
            _recordList.Add(io);
        }

        void AddRecord(string label, string value)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("record-row");
            var l = new Label(label) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("record-label");
            var v = new Label(value) { pickingMode = PickingMode.Ignore };
            v.AddToClassList("record-value");
            row.Add(l);
            row.Add(v);
            _recordList.Add(row);
        }

        public int RecordRowCount => _recordList != null ? _recordList.childCount : 0;

        // ------------------------------------------------------------------
        // マップ
        // ------------------------------------------------------------------
        AreaLayout MapArea => _collect != null ? _collect.Area : Areas.Current;

        AreaLayout _viewArea;   // 大きな地図に出しているエリア（null なら、いまいるエリア）
        AreaLayout ViewArea => _viewArea ?? MapArea;

        /// <summary>大きな地図に出しているエリアの ID。</summary>
        public string MapShowing => ViewArea.Id;

        /// <summary>名所を見つけたか（ほかのエリアの名所は、保存データで見る）。</summary>
        bool PlaceKnown(LandmarkDef lm) => (_collect != null && _collect.IsDiscovered(lm.id)) || SaveSystem.Data.places.Contains(lm.id);

        /// <summary>
        /// 地図の下のエリアのボタン：そのエリアの地図に切りかえる（移動はしない）。まだ行ったことがないエリアは見られない。
        /// ほかのエリアの地図では、見つけた名所をタップすると、そのエリアのその名所へ移動する。
        /// </summary>
        public bool ShowAreaMap(string areaId)
        {
            var area = Areas.Get(areaId);
            if (area == null || area.Id != areaId) return false;
            bool here = area == MapArea;
            if (!here && !SaveSystem.Data.visited.Contains(areaId))
            {
                UiToast("まだ行ったことがない場所。木の根のトンネルを探そう", "icon-lock");
                return false;
            }
            _viewArea = here ? null : area;
            Texture2D tex = here ? _mapTexture : MapProvider?.Invoke(area);
            if (tex != null) _bigmap.style.backgroundImage = new StyleBackground(tex);
            _mapZoom = 1f;
            _mapOrigin = Vector2.zero;
            RefreshBigMap();
            ApplyMapView();
            return true;
        }

        void BuildMarkers()
        {
            foreach (var m in _miniMarkers.Values) m.RemoveFromHierarchy();
            _miniMarkers.Clear();
            foreach (var g in _miniGates) g.RemoveFromHierarchy();
            _miniGates.Clear();
            foreach (var lm in MapArea.Landmarks)
            {
                var mk = new VisualElement { pickingMode = PickingMode.Ignore };
                mk.AddToClassList("map-marker");
                _minimapImage.Add(mk);
                _miniMarkers[lm.id] = mk;
            }
            foreach (var g in MapArea.Gates)
            {
                var mk = new VisualElement { pickingMode = PickingMode.Ignore };
                mk.AddToClassList("map-marker");
                mk.AddToClassList("map-marker--gate");
                Vector2 uv = WorldToMap(new Vector3(g.position.x, 0f, g.position.y));
                mk.style.left = uv.x * 440f - 13f;
                mk.style.top = uv.y * 440f - 13f;
                _minimapImage.Add(mk);
                _miniGates.Add(mk);
            }
            if (_miniDots.Count == 0)
            {
                for (int i = 0; i < 12; i++)
                {
                    var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                    dot.AddToClassList("map-dot");
                    dot.style.display = DisplayStyle.None;
                    _minimapImage.Add(dot);
                    _miniDots.Add(dot);
                }
            }
            if (_miniCreatures.Count == 0)
            {
                for (int i = 0; i < 4; i++)
                {
                    var q = new Label("？") { pickingMode = PickingMode.Ignore };
                    q.AddToClassList("map-creature");
                    q.style.display = DisplayStyle.None;
                    _minimapImage.Add(q);
                    _miniCreatures.Add(q);
                }
            }
            foreach (var dot in _miniDots) dot.BringToFront();
            foreach (var q in _miniCreatures) q.BringToFront();
            RefreshMarkers();
        }

        void RefreshMarkers()
        {
            foreach (var lm in MapArea.Landmarks)
            {
                if (!_miniMarkers.TryGetValue(lm.id, out var mk)) continue;
                bool known = _collect != null && _collect.IsDiscovered(lm.id);
                mk.EnableInClassList("map-marker--place", known);
                mk.EnableInClassList("map-marker--unknown", !known);
                Vector2 uv = WorldToMap(new Vector3(lm.position.x, 0f, lm.position.y));
                mk.style.left = uv.x * 440f - 13f;
                mk.style.top = uv.y * 440f - 13f;
            }
        }

        /// <summary>XZ の場所が、地図のどこか（左上が 0、右下が 1）。</summary>
        public static Vector2 MapPoint(Vector2 xz) => WorldToMap(new Vector3(xz.x, 0f, xz.y));

        static Vector2 WorldToMap(Vector3 p)
        {
            float e = WorldGenerator.MapExtent;
            return new Vector2((p.x + e) / (2f * e), 1f - (p.z + e) / (2f * e));
        }

        static float Size(VisualElement e, float fallback)
        {
            float w = e.contentRect.width;
            return float.IsNaN(w) || w < 1f ? fallback : w;
        }

        void UpdateMinimap()
        {
            if (_worm == null) return;
            Vector3 p = _worm.CenterPosition;
            Vector2 uv = WorldToMap(p);
            float inner = Size(_minimapMask, 212f);
            _minimapImage.style.left = inner * 0.5f - uv.x * 440f;
            _minimapImage.style.top = inner * 0.5f - uv.y * 440f;
            Vector3 h = _worm.Heading;
            float yaw = Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg;
            // 設定で「ミニマップを回転」なら、カメラの向きが上になるように回す
            float camYaw = 0f;
            if (SaveSystem.Settings.minimapRotate && _cam != null)
            {
                Vector3 cf = _cam.forward;
                camYaw = Mathf.Atan2(cf.x, cf.z) * Mathf.Rad2Deg;
            }
            _minimapMask.style.rotate = new Rotate(new Angle(-camYaw, AngleUnit.Degree));
            _minimapPlayer.style.rotate = new Rotate(new Angle(yaw - camYaw, AngleUnit.Degree));
            if (_minimapNorth != null)
            {
                float a = -camYaw * Mathf.Deg2Rad;
                float half = inner * 0.5f;
                _minimapNorth.style.left = half + Mathf.Sin(a) * (half - 12f) - 6f;
                _minimapNorth.style.top = half - Mathf.Cos(a) * (half - 12f) - 12f;
            }

            // 近くにある未回収のしずくを点で表示
            int i = 0;
            if (_collect != null)
            {
                foreach (var d in _collect.RemainingDrops())
                {
                    if (i >= _miniDots.Count) break;
                    if ((new Vector2(d.x - p.x, d.z - p.z)).sqrMagnitude > 14f * 14f) continue;
                    Vector2 du = WorldToMap(d);
                    var dot = _miniDots[i++];
                    dot.style.display = DisplayStyle.Flex;
                    dot.style.left = du.x * 440f - 4.5f;
                    dot.style.top = du.y * 440f - 4.5f;
                }
            }
            for (; i < _miniDots.Count; i++) _miniDots[i].style.display = DisplayStyle.None;
            // 近くにいる、まだ図鑑にのっていないいきものは「？」で知らせる
            int nc = CreatureSource != null ? CreatureSource.UndiscoveredNear(p, 12f, _nearCreatures, _miniCreatures.Count) : 0;
            for (int k = 0; k < _miniCreatures.Count; k++)
            {
                var q = _miniCreatures[k];
                if (k >= nc)
                {
                    if (q.style.display != DisplayStyle.None) q.style.display = DisplayStyle.None;
                    continue;
                }
                Vector2 cu = WorldToMap(_nearCreatures[k]);
                q.style.display = DisplayStyle.Flex;
                q.style.left = cu.x * 440f - 10f;
                q.style.top = cu.y * 440f - 10f;
                q.style.rotate = new Rotate(new Angle(camYaw, AngleUnit.Degree));
            }
            // 遠くの未発見の名所は表示しない
            foreach (var lm in MapArea.Landmarks)
            {
                if (!_miniMarkers.TryGetValue(lm.id, out var mk)) continue;
                bool known = _collect != null && _collect.IsDiscovered(lm.id);
                float dist = Vector2.Distance(new Vector2(p.x, p.z), lm.position);
                mk.style.display = known || dist < 32f ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        void AddBigItem(VisualElement el, Vector2 uv, Vector2 offset)
        {
            _bigmap.Add(el);
            _bigItems.Add((el, uv, offset));
        }

        void RefreshBigMap()
        {
            foreach (var it in _bigItems) it.el.RemoveFromHierarchy();
            _bigItems.Clear();
            _spreadDirty = true;
            var area = ViewArea;
            bool here = area == MapArea;
            // しずくと名所をぜんぶ見つけたエリアは、題に★
            _mapTitle.text = area.DisplayName + "の地図" + (Collectibles.IsAreaComplete(area) ? "　★" : "");
            // 集めたしずくの場所に、小さな点（いまいるエリア）
            if (_collect != null && here)
                for (int i = 0; i < _collect.TotalDrops; i++)
                {
                    if (!_collect.IsDropTaken(i)) continue;
                    var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                    dot.AddToClassList("map-taken");
                    AddBigItem(dot, WorldToMap(_collect.DropPosition(i)), new Vector2(-4f, -4f));
                }
            foreach (var lm in area.Landmarks)
            {
                bool known = PlaceKnown(lm);
                Vector2 uv = WorldToMap(new Vector3(lm.position.x, 0f, lm.position.y));
                var mk = new VisualElement { pickingMode = PickingMode.Ignore };
                mk.AddToClassList("map-marker");
                mk.AddToClassList(known ? "map-marker--place" : "map-marker--unknown");
                mk.EnableInClassList("map-marker--go", known);   // タップで行ける
                mk.style.width = 34;
                mk.style.height = 34;
                AddBigItem(mk, uv, new Vector2(-17f, -17f));
                var lbl = new Label(known ? lm.name : "？？？") { pickingMode = PickingMode.Ignore };
                lbl.AddToClassList("bigmap-label");
                AddBigItem(lbl, uv, new Vector2(-100f, 15f));
            }
            foreach (var g in area.Gates)
            {
                Vector2 uv = WorldToMap(new Vector3(g.position.x, 0f, g.position.y));
                var mk = new VisualElement { pickingMode = PickingMode.Ignore };
                mk.AddToClassList("map-marker");
                mk.AddToClassList("map-marker--gate");
                mk.style.width = 38;
                mk.style.height = 38;
                AddBigItem(mk, uv, new Vector2(-19f, -19f));
                var lbl = new Label(g.label) { pickingMode = PickingMode.Ignore };
                lbl.AddToClassList("bigmap-label");
                AddBigItem(lbl, uv, new Vector2(-100f, 17f));
            }
            // おまかせ歩きの行き先
            if (here && AutoWalking && AutoWalkTarget is Vector3 aw)
            {
                var goal = new VisualElement { pickingMode = PickingMode.Ignore };
                goal.AddToClassList("map-walk-goal");
                AddBigItem(goal, WorldToMap(aw), new Vector2(-12f, -12f));
            }
            // のこりが少ないときは、だいたいの場所を丸で教える（ぴったりではなく、少しずらす。いまいるエリアだけ）
            if (_collect != null && here)
            {
                var left = _collect.RemainingDrops().ToList();
                if (left.Count > 0 && left.Count <= 5)
                {
                    for (int k = 0; k < left.Count; k++)
                    {
                        var hint = new VisualElement { pickingMode = PickingMode.Ignore };
                        hint.AddToClassList("map-hint");
                        hint.style.width = 64;
                        hint.style.height = 64;
                        float a = (left[k].x * 12.9898f + left[k].z * 78.233f) % 6.2832f;
                        Vector2 jitter = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 14f;
                        AddBigItem(hint, WorldToMap(left[k]), new Vector2(-32f, -32f) + jitter);
                    }
                }
            }
            if (_bigmapHere == null)
            {
                _bigmapHere = new Label("いまここ") { pickingMode = PickingMode.Ignore };
                _bigmapHere.AddToClassList("legend-here");
                _bigmapHere.style.position = Position.Absolute;
                _bigmap.Add(_bigmapHere);
            }
            _bigmapView?.BringToFront();
            _bigmapHere.BringToFront();
            _bigmapPlayer.BringToFront();
            _mapTools?.BringToFront();
            // ほかのエリアの地図には、しゃくとりむし（いまここ）は出さない
            _bigmapHere.style.display = here ? DisplayStyle.Flex : DisplayStyle.None;
            _bigmapPlayer.style.display = here ? DisplayStyle.Flex : DisplayStyle.None;
            if (_bigmapView != null) _bigmapView.style.display = here && _worm != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (_mapHereButton != null) _mapHereButton.style.display = here && _worm != null ? DisplayStyle.Flex : DisplayStyle.None;
            LayoutBigMap();

            _legend.Clear();
            // いちばん上に、このエリアのいきものの数（字がふえても、ここはスクロールするので、はみ出さない）
            if (area != Areas.Tutorial)
            {
                var info = new Label(CreatureSummary(area)) { name = "map-creatures", pickingMode = PickingMode.Ignore };
                info.AddToClassList("legend-info");
                _legend.Add(info);
            }
            // 見つけた名所を上に（すぐ「ここへ」を押せる）
            foreach (var lm in area.Landmarks.OrderBy(l => PlaceKnown(l) ? 0 : 1))
            {
                bool known = PlaceKnown(lm);
                var row = new VisualElement();
                row.AddToClassList("legend-row");
                var icon = new VisualElement();
                icon.AddToClassList("icon");
                icon.AddToClassList(known ? "icon-place" : "map-marker--unknown");
                var col = new VisualElement { style = { flexShrink = 1, flexGrow = 1 } };
                // いま、その名所の中にいるなら「（いまここ）」
                bool inside = here && known && _worm != null && Collectibles.IsInside(lm, _worm.HeadPosition);
                var name = new Label(known ? lm.name + (inside ? "（いまここ）" : "") : "まだ見つけていない場所");
                name.AddToClassList("legend-name");
                if (!known) name.AddToClassList("legend-name--unknown");
                col.Add(name);
                if (known)
                {
                    var desc = new Label(lm.description);
                    desc.AddToClassList("legend-desc");
                    col.Add(desc);
                }
                row.Add(icon);
                row.Add(col);
                if (known)
                {
                    // 見つけた名所へは、地図からすぐ行ける
                    int lmId = lm.id;
                    var go = new Button { text = "ここへ" };
                    go.AddToClassList("legend-go");
                    go.clicked += () =>
                    {
                        AudioManager.Instance?.Click();
                        ShowMap(false);
                        if (here) FastTravelRequested?.Invoke(lmId);
                        else LandmarkTravelRequested?.Invoke(lmId);   // ほかのエリアの名所へ
                    };
                    row.Add(go);
                }
                _legend.Add(row);
            }
            if (_collect != null && here)
            {
                int rest = _collect.TotalDrops - _collect.CollectedDrops;
                _mapSummary.text = $"{area.DropName} {_collect.CollectedDrops} / {_collect.TotalDrops}　　名所 {_collect.DiscoveredPlaces} / {_collect.TotalPlaces}" +
                                   (rest > 0 && rest <= 5 ? $"\nのこり {rest} 個：青い丸のあたりをさがしてみよう" : "\n見つけた名所やトンネルをタップすると、すぐに移動できます");
            }
            else if (!here)
            {
                _mapSummary.text = $"{area.DropName} {Collectibles.CollectedIn(area)} / {area.DropCount}　　名所 {Collectibles.DiscoveredIn(area)} / {area.Landmarks.Count}" +
                                   "\n見つけた名所をタップすると、そこへ移動できます";
            }
            BuildAreaChips();
        }

        bool _bigmapFitted;
        Vector2 _bigmapScreen;
        bool _spreadDirty = true;
        float _spreadSize;
        Vector2 _spreadHere;
        readonly List<Rect> _placedLabels = new List<Rect>();
        readonly Dictionary<VisualElement, float> _labelTop = new Dictionary<VisualElement, float>();
        readonly Dictionary<VisualElement, float> _labelDx = new Dictionary<VisualElement, float>();

        /// <summary>
        /// 小さい地図（スマホなど）では名前の字を少し小さくし、近くの名前と重なるときは、
        /// 印の下 → 上 → もう一段下 → もう一段上 の順に、空いている所へずらす（地図の大きさや中身が変わったときだけ計算）。
        /// </summary>
        void SpreadBigMapLabels(float size, Vector2 here)
        {
            _spreadDirty = false;
            _spreadSize = size;
            _spreadHere = here;
            _labelTop.Clear();
            _labelDx.Clear();
            float font = Mathf.Round(Mathf.Lerp(13f, 16f, Mathf.InverseLerp(340f, 614f, size)));
            _placedLabels.Clear();
            // 「いまここ」（しゃくとりむしの印の上）は動かさないので、先に場所をとっておく
            if (here.x > -900f) _placedLabels.Add(new Rect(here.x - 36f, here.y - 48f, 72f, 26f));
            float[] tries = new float[4];
            foreach (var it in _bigItems.Where(i => i.el is Label).OrderBy(i => i.uv.y))
            {
                var l = (Label)it.el;
                l.style.fontSize = font;
                float w = Mathf.Min(200f, l.text.Length * font) + 4f, h = font * 1.4f;
                Vector2 sc = MapToScreen(it.uv, size);
                float cx = sc.x, cy = sc.y;
                float below = cy + it.offset.y, above = cy - it.offset.y - h;
                tries[0] = below; tries[1] = above; tries[2] = below + h; tries[3] = above - h;
                Rect pick = default;
                bool found = false;
                foreach (float dx in new[] { 0f, -0.35f, 0.35f })
                {
                    foreach (float y in tries)
                    {
                        var r = new Rect(cx - w * 0.5f + dx * w, y, w, h);
                        if (!_placedLabels.Any(p => p.Overlaps(r)))
                        {
                            pick = r;
                            found = true;
                            break;
                        }
                    }
                    if (found) break;
                }
                // （名前の字の幅は、ラベルの幅 200 のまん中に寄せてかかれるので、横にずらす分は left で動かす）
                l.style.display = found ? DisplayStyle.Flex : DisplayStyle.None;
                if (!found) continue;
                _placedLabels.Add(pick);
                _labelTop[l] = pick.y;
                _labelDx[l] = pick.center.x - cx;
            }
        }

        /// <summary>
        /// 縦長の画面では、地図をウィンドウの幅（と画面の高さの 4 割弱）に入る正方形にする。
        /// （USS の aspect-ratio は max-width を見ないので、大きさはここで決める）
        /// </summary>
        void FitBigMap()
        {
            float screenH = _root.panel != null ? SafeRect.height : 0f;
            if (float.IsNaN(screenH) || screenH < 1f) return;
            float side;
            if (!IsPortrait)
            {
                // 横向き：ふつうは USS の大きさ（620、低い画面は 430）。ウィンドウが画面に入らないときは、地図の行の高さまで小さく
                // （ウィンドウは max-height で画面に入り、地図の行がちぢむ。画面が変わったら、もとの大きさからはかりなおす）
                float full = IsShort ? 430f : 620f;
                Vector2 scr = new Vector2(SafeRect.width, screenH);
                if (scr != _bigmapScreen)
                {
                    _bigmapScreen = scr;
                    if (_bigmapFitted)
                    {
                        // もとの大きさにもどす（形が変わるので、もう一度よばれる）
                        _bigmap.style.width = StyleKeyword.Null;
                        _bigmap.style.height = StyleKeyword.Null;
                        _bigmapFitted = false;
                        return;
                    }
                }
                float rowH = _bigmap.parent.contentRect.height;
                if (float.IsNaN(rowH) || rowH < 1f) return;
                side = Mathf.Floor(Mathf.Min(full, rowH));
                if (!_bigmapFitted && side >= full - 0.5f) return;
            }
            else
            {
                float avail = _bigmap.parent.contentRect.width;
                if (float.IsNaN(avail) || avail < 1f) return;
                side = Mathf.Floor(Mathf.Min(avail, 480f, screenH * 0.38f));
            }
            if (!_bigmapFitted || Mathf.Abs(_bigmap.layout.width - side) > 0.5f || Mathf.Abs(_bigmap.layout.height - side) > 0.5f)
            {
                _bigmap.style.width = side;
                _bigmap.style.height = side;
            }
            _bigmapFitted = true;
        }

        void LayoutBigMap()
        {
            float size = Size(_bigmap, 614f);
            Vector2 here = _worm != null && ViewArea == MapArea && _bigmapHere != null ? MapToScreen(WorldToMap(_worm.CenterPosition), size) : new Vector2(-999f, -999f);
            if (_spreadDirty || Mathf.Abs(size - _spreadSize) > 0.5f || (here - _spreadHere).sqrMagnitude > 16f) SpreadBigMapLabels(size, here);
            foreach (var it in _bigItems)
            {
                Vector2 sc = MapToScreen(it.uv, size);
                it.el.style.left = sc.x + it.offset.x + (_labelDx.TryGetValue(it.el, out float dx) ? dx : 0f);
                it.el.style.top = _labelTop.TryGetValue(it.el, out float top) ? top : sc.y + it.offset.y;
            }
            if (_worm != null && ViewArea == MapArea)
            {
                Vector2 sc = MapToScreen(WorldToMap(_worm.CenterPosition), size);
                _bigmapPlayer.style.left = sc.x - 18f;
                _bigmapPlayer.style.top = sc.y - 18f;
                Vector3 h = _worm.Heading;
                _bigmapPlayer.style.rotate = new Rotate(new Angle(Mathf.Atan2(h.x, h.z) * Mathf.Rad2Deg, AngleUnit.Degree));
                if (_bigmapHere != null)
                {
                    _bigmapHere.style.left = sc.x - 34f;
                    _bigmapHere.style.top = sc.y - 46f;
                }
                if (_bigmapView != null && _cam != null)
                {
                    // カメラの向いている方（見ている所）を、うすい扇形で
                    Vector3 f = _cam.forward;
                    _bigmapView.style.left = sc.x - 60f;
                    _bigmapView.style.top = sc.y - 60f;
                    _bigmapView.style.rotate = new Rotate(new Angle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, AngleUnit.Degree));
                }
            }
        }

        Vector2 MapToScreen(Vector2 uv, float size) => (uv - _mapOrigin) * (_mapZoom * size);
        Vector2 ScreenToMap(Vector2 local, float size) => _mapOrigin + local / (_mapZoom * size);

        /// <summary>大きな地図を拡大・縮小する（pivot：地図の上の、動かさない点。null ならまん中）。</summary>
        public void SetMapZoom(float zoom, Vector2? pivot = null)
        {
            float size = Size(_bigmap, 614f);
            Vector2 pv = pivot ?? new Vector2(size, size) * 0.5f;
            Vector2 at = ScreenToMap(pv, size);
            _mapZoom = Mathf.Clamp(zoom, 1f, MapZoomMax);
            _mapOrigin = at - pv / (_mapZoom * size);
            ApplyMapView();
        }

        /// <summary>拡大した地図を動かす（見えている所の左上を、地図の uv で）。</summary>
        public void PanMap(Vector2 origin)
        {
            _mapOrigin = origin;
            ApplyMapView();
        }

        /// <summary>いまいる所を、地図のまん中に（拡大していなければ 2 倍にして）。</summary>
        public void CenterMapOnWorm()
        {
            if (_worm == null || ViewArea != MapArea) return;
            if (_mapZoom < 1.5f) _mapZoom = 2f;
            _mapOrigin = WorldToMap(_worm.CenterPosition) - Vector2.one * (0.5f / _mapZoom);
            ApplyMapView();
        }

        /// <summary>拡大と、見えている所を、地図の絵と印に入れる。</summary>
        void ApplyMapView()
        {
            if (_bigmap == null) return;
            float m = 1f - 1f / _mapZoom;
            _mapOrigin = new Vector2(Mathf.Clamp(_mapOrigin.x, 0f, m), Mathf.Clamp(_mapOrigin.y, 0f, m));
            float size = Size(_bigmap, 614f);
            float full = size * _mapZoom;
            _bigmap.style.backgroundRepeat = new BackgroundRepeat(Repeat.NoRepeat, Repeat.NoRepeat);
            _bigmap.style.backgroundSize = new BackgroundSize(new Length(full), new Length(full));
            _bigmap.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Left, new Length(-_mapOrigin.x * full));
            _bigmap.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top, new Length(-_mapOrigin.y * full));
            _spreadDirty = true;
            if (_mapTools != null)
            {
                _mapZoomIn?.SetEnabled(_mapZoom < MapZoomMax - 0.01f);
                _mapZoomOut?.SetEnabled(_mapZoom > 1.01f);
            }
            LayoutBigMap();
        }

        float MapPointerSpread()
        {
            var ps = _mapPointers.Values.Take(2).ToArray();
            return ps.Length < 2 ? 0f : Vector2.Distance(ps[0], ps[1]);
        }

        Vector2 MapPointerMid()
        {
            var ps = _mapPointers.Values.Take(2).ToArray();
            return ps.Length < 2 ? Vector2.zero : (ps[0] + ps[1]) * 0.5f;
        }

        /// <summary>地図の右上の、＋（拡大）・－（縮小）・いまここ のボタンと、カメラの向きの扇形。</summary>
        void BuildMapTools()
        {
            _mapTools = new VisualElement { name = "map-tools" };
            _mapTools.AddToClassList("map-tools");
            Button Tool(string text, string name, Action a)
            {
                var b = new Button { text = text, name = name };
                b.AddToClassList("map-tool");
                b.clicked += () =>
                {
                    AudioManager.Instance?.Click();
                    a();
                };
                b.RegisterCallback<ClickEvent>(e => e.StopPropagation());   // 地図のタップ（移動）にしない
                _mapTools.Add(b);
                return b;
            }
            _mapZoomIn = Tool("＋", "map-zoom-in", () => SetMapZoom(_mapZoom * 1.5f));
            _mapZoomOut = Tool("－", "map-zoom-out", () => SetMapZoom(_mapZoom / 1.5f));
            _mapHereButton = Tool("◎", "map-here", CenterMapOnWorm);
            _bigmap.Add(_mapTools);
            _bigmapView = new VisualElement { pickingMode = PickingMode.Ignore };
            _bigmapView.AddToClassList("bigmap-view");
            _bigmapView.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D;
                Vector2 c = new Vector2(60f, 60f);
                p.fillColor = new Color(1f, 0.97f, 0.72f, 0.34f);
                p.BeginPath();
                p.MoveTo(c);
                p.Arc(c, 58f, Angle.Degrees(-125f), Angle.Degrees(-55f));
                p.ClosePath();
                p.Fill();
            };
            _bigmap.Add(_bigmapView);
        }

        /// <summary>そのエリアにすむいきもののうち、見つけた数（地図の上の字）。</summary>
        static string CreatureSummary(AreaLayout area)
        {
            var list = SpeciesCatalog.Regular.Where(s => LivesIn(s, area.DisplayName)).ToList();
            return $"いきもの {list.Count(s => Creatures.IsDiscovered(s.id))} / {list.Count}";
        }

        /// <summary>地図で、前／次の行ったことのあるエリアの地図へ（PageUp・PageDown・LB・RB）。</summary>
        public bool CycleAreaMap(int step)
        {
            if (MapArea == Areas.Tutorial) return false;
            var list = Areas.All.Where(a => a == MapArea || SaveSystem.Data.visited.Contains(a.Id)).ToList();
            if (list.Count < 2) return false;
            int i = Mathf.Max(0, list.IndexOf(ViewArea));
            var next = list[(i + step + list.Count) % list.Count];
            AudioManager.Instance?.Click();
            return ShowAreaMap(next.Id);
        }

        /// <summary>地図をタップしたときに、届く範囲（地図の上のピクセル）。</summary>
        public const float MapTapReach = 40f;

        /// <summary>
        /// 地図のタップ（uv は地図の左上が 0、右下が 1）：見つけた名所の近くなら、そこへすぐ移動する（ほかのエリアの地図なら、そのエリアへ）。
        /// 木の根のトンネルの近くなら、その先のエリアへ（行ったことがあれば。ほかのエリアの地図では、その先のエリアの地図に切りかえる）。
        /// 移動したり、地図を切りかえたりしたら true。
        /// </summary>
        public bool TapBigMap(Vector2 uv)
        {
            var area = ViewArea;
            bool here = area == MapArea;
            float size = Size(_bigmap, 614f) * _mapZoom;   // 拡大しているときは、印どうしもはなれる
            float best = MapTapReach;
            LandmarkDef place = null, unknown = null;
            GateDef gate = null;
            foreach (var lm in area.Landmarks)
            {
                float d = (WorldToMap(new Vector3(lm.position.x, 0f, lm.position.y)) - uv).magnitude * size;
                if (d >= best) continue;
                best = d;
                bool known = PlaceKnown(lm);
                place = known ? lm : null;
                unknown = known ? null : lm;
            }
            foreach (var g in area.Gates)
            {
                float d = (WorldToMap(new Vector3(g.position.x, 0f, g.position.y)) - uv).magnitude * size;
                if (d >= best) continue;
                best = d;
                gate = g;
                place = unknown = null;
            }
            if (gate != null)
            {
                AudioManager.Instance?.Click();
                return here ? RequestTravel(gate.targetArea) : ShowAreaMap(gate.targetArea);
            }
            if (place != null)
            {
                AudioManager.Instance?.Click();
                ShowMap(false);
                if (here) FastTravelRequested?.Invoke(place.id);
                else LandmarkTravelRequested?.Invoke(place.id);
                return true;
            }
            if (unknown != null)
            {
                // 見つけていない名所：もう一度タップすると、そこまで歩いて行く（おまかせ歩き）
                if (here && _walkAsk == unknown && Time.unscaledTime - _walkAskAt < 4f)
                {
                    _walkAsk = null;
                    ShowMap(false);
                    WalkToRequested?.Invoke(new Vector3(unknown.position.x, 0f, unknown.position.y), Mathf.Max(1.5f, unknown.radius * 0.6f));
                    return true;
                }
                _walkAsk = unknown;
                _walkAskAt = Time.unscaledTime;
                UiToast(here ? "まだ見つけていない場所。もう一度タップすると、歩いて行くよ" : "まだ見つけていない場所。まずは歩いて行ってみよう", "icon-lock");
            }
            return false;
        }

        /// <summary>
        /// 地図の下の「エリアの地図」ボタン。押すと、そのエリアの地図に切りかわる（移動はしない）。
        /// 一度行ったエリアの地図だけ見られる。いまいるエリアには「いまここ」、出している地図のボタンは色がかわる。
        /// </summary>
        void BuildAreaChips()
        {
            _mapAreas.Clear();
            var here = MapArea;
            var shown = ViewArea;
            // 練習の森では、ほかのエリアの地図は出さない
            bool practice = here == Areas.Tutorial;
            _mapAreas.style.display = practice ? DisplayStyle.None : DisplayStyle.Flex;
            var areasTitle = _root.Q<Label>(className: "map-areas-title");
            if (areasTitle != null) areasTitle.style.display = practice ? DisplayStyle.None : DisplayStyle.Flex;
            if (practice) return;
            foreach (var area in Areas.All)
            {
                bool isHere = area == here;
                bool visited = isHere || SaveSystem.Data.visited.Contains(area.Id);
                var chip = new Button { text = visited ? area.DisplayName : "？？？" };
                chip.AddToClassList("area-chip");
                chip.EnableInClassList("area-chip--here", isHere);
                chip.EnableInClassList("area-chip--shown", area == shown);
                chip.EnableInClassList("area-chip--locked", !visited);
                chip.EnableInClassList("area-chip--done", visited && Collectibles.IsAreaComplete(area));   // めぐり終えたエリアは金色のふち
                if (visited)
                {
                    // そのエリアで集めた・見つけた割合を、ボタンの下のふちの細い棒で（字をふやすと、はみ出る）
                    int got = Collectibles.CollectedIn(area) + Collectibles.DiscoveredIn(area);
                    int all = Mathf.Max(1, area.DropCount + area.Landmarks.Count);
                    var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                    bar.AddToClassList("area-chip-bar");
                    bar.style.width = Length.Percent(Mathf.Clamp01((float)got / all) * 100f);
                    chip.Add(bar);
                }
                if (isHere)
                {
                    // いまいるエリアは、緑の色と、名前の左の小さな丸い印で（「（ここ）」を名前に足すと、長い名前（山小屋など）がボタンからはみ出た）
                    var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                    dot.AddToClassList("area-chip-here-dot");
                    chip.Add(dot);
                }
                string id = area.Id;
                chip.clicked += () =>
                {
                    AudioManager.Instance?.Click();
                    ShowAreaMap(id);
                };
                _mapAreas.Add(chip);
            }
        }

        /// <summary>
        /// タッチの「糸」ボタンに出す字（上の小さな字・大きな字）と、ようす（0 = いまは使えない、1 = 使える、2 = いまが使いどき）。
        /// 糸ボタンは場面で役目がかわるので、押すとどうなるかを、そのまま字で見せる。
        /// </summary>
        public static (string top, string main, int state) SilkButton(bool reeling, bool hanging, bool falling, bool canCatch, bool canDrop, bool steep, bool canHop = true)
        {
            if (reeling) return ("糸を", "はなす", 1);              // ねらった糸をたぐっている途中：やめて落ちる
            if (hanging) return ("長押しで", "のぼる", 1);          // ぶら下がり中：長押しで糸をのぼる
            if (falling) return canCatch ? ("糸で", "つかまる", 2) : ("", "糸", 0);
            if (canDrop) return ("糸で", "ぶら下がる", 2);          // がけのふち
            if (steep) return ("壁から", "はなれる", 1);            // 壁や裏側：はなれて落ちる
            if (canHop) return ("ぴょんと", "とぶ", 1);              // 平らな所：跳ぶ（長押しでためる）
            return ("がけのふちで", "糸", 0);                        // いまは使えない（がけのふちで使う）
        }

        /// <summary>タッチの「糸」ボタンの字（テスト用）。</summary>
        public string SilkButtonText => _silkLabel != null ? (_silkTop != null && _silkTop.style.display != DisplayStyle.None ? _silkTop.text : "") + _silkLabel.text : "";
        public bool SilkButtonIdle => _silkButton != null && _silkButton.ClassListContains("touch-button--idle");
        public bool SilkButtonReady => _silkButton != null && _silkButton.ClassListContains("touch-button--ready");

        /// <summary>すみかの名前（「山」と「山小屋」はべつ）に、そのエリアがあるか。</summary>
        public static bool LivesIn(SpeciesDef sp, string area)
        {
            if (sp == null || string.IsNullOrEmpty(sp.areaLabel)) return false;
            foreach (var a in sp.areaLabel.Split('・'))
                if (a == area) return true;
            return false;
        }

        /// <summary>地図の下のエリアのボタンを押す（テスト用。index は 森・川辺・公園・山・山小屋・海岸・神社 の順）。</summary>
        public bool PressAreaChip(int index)
        {
            if (_mapAreas == null || index < 0 || index >= _mapAreas.childCount || !(_mapAreas[index] is Button b)) return false;
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
            return true;
        }

        /// <summary>地図からエリア移動を頼む。まだ行ったことのないエリアにはトンネルを通って行く必要がある。</summary>
        public bool RequestTravel(string areaId)
        {
            var area = Areas.Get(areaId);
            if (area == null || area.Id != areaId || area == MapArea) return false;
            if (!SaveSystem.Data.visited.Contains(areaId))
            {
                UiToast("まだ行ったことがない場所。木の根のトンネルを探そう", "icon-lock");
                return false;
            }
            ShowMap(false);
            TravelRequested?.Invoke(areaId);
            return true;
        }

        // ------------------------------------------------------------------
        // ドラッグで視点・タッチ操作
        // ------------------------------------------------------------------
        void SetupLookArea()
        {
            _look.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) GameInput.MarkTouch();
                _look.CapturePointer(e.pointerId);
                _lookPointers[e.pointerId] = e.position;
                _tapStart[e.pointerId] = (e.position, Time.unscaledTime);
                AudioManager.Instance?.StartMusic();
            });
            _look.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_lookPointers.ContainsKey(e.pointerId)) return;
                Vector2 prev = _lookPointers[e.pointerId];
                if (_lookPointers.Count >= 2)
                {
                    // 2本指でピンチズーム
                    float before = PinchDistance();
                    _lookPointers[e.pointerId] = e.position;
                    float after = PinchDistance();
                    GameInput.AddZoom((after - before) * 0.01f);
                    return;
                }
                _lookPointers[e.pointerId] = e.position;
                Vector2 d = (Vector2)e.position - prev;
                GameInput.AddLook(new Vector2(d.x, -d.y));
            });
            EventCallback<PointerUpEvent> up = e =>
            {
                _lookPointers.Remove(e.pointerId);
                if (_look.HasPointerCapture(e.pointerId)) _look.ReleasePointer(e.pointerId);
                if (_tapStart.TryGetValue(e.pointerId, out var st))
                {
                    _tapStart.Remove(e.pointerId);
                    bool tap = Time.unscaledTime - st.time < 0.3f && Vector2.Distance(st.pos, e.position) < 14f;
                    if (tap) OnLookTap(e.position, e.pointerType == UnityEngine.UIElements.PointerType.touch);
                }
            };
            _look.RegisterCallback(up);
            _look.RegisterCallback<PointerCancelEvent>(e => _lookPointers.Remove(e.pointerId));
        }

        /// <summary>画面をタップしたとき：写真モードならもどる。タッチですばやく 2 回ならカメラを後ろへ。</summary>
        public void OnLookTap(Vector2 pos, bool touch)
        {
            if (_photoMode)
            {
                PhotoRequested?.Invoke();
                return;
            }
            if (!touch) return;
            if (Time.unscaledTime - _lastTapTime < 0.35f && Vector2.Distance(pos, _lastTapPos) < 60f)
            {
                GameInput.VirtualRecenter = true;
                _lastTapTime = -9f;
                _tapPending = false;
                return;
            }
            _lastTapTime = Time.unscaledTime;
            _lastTapPos = pos;
            _tapPending = true;   // 2 回目のタップがなければ、そこまで歩いて行く
        }

        /// <summary>タッチの 1 回だけのタップ（2 回タップでなかった）：そこまで歩いて行く。</summary>
        void UpdatePendingTap()
        {
            if (!_tapPending || Time.unscaledTime - _lastTapTime < 0.36f) return;
            _tapPending = false;
            if (_root?.panel == null || AnyOverlayOpen || IsPhotoMode || !SaveSystem.Settings.tapToWalk) return;   // 設定で、タップで歩かないようにできる
            Rect r = _root.worldBound;
            if (r.width < 1f || r.height < 1f) return;
            Vector2 screen = new Vector2(_lastTapPos.x / r.width * Screen.width, Screen.height - _lastTapPos.y / r.height * Screen.height);
            WalkToScreenPoint?.Invoke(screen);
        }

        float PinchDistance()
        {
            if (_lookPointers.Count < 2) return 0f;
            var e = _lookPointers.Values.GetEnumerator();
            e.MoveNext();
            Vector2 a = e.Current;
            e.MoveNext();
            Vector2 b = e.Current;
            return Vector2.Distance(a, b);
        }

        void SetupTouch()
        {
            // 画面の左側に指を置くと、そこにスティックが出る
            _moveZone.RegisterCallback<PointerDownEvent>(e =>
            {
                if (_joyPointer != -1) return;
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) GameInput.MarkTouch();
                _joyPointer = e.pointerId;
                _moveZone.CapturePointer(e.pointerId);
                BeginJoystick(_touch.WorldToLocal(e.position));
                AudioManager.Instance?.StartMusic();
            });
            _moveZone.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (e.pointerId == _joyPointer) DragJoystick(_touch.WorldToLocal(e.position));
            });
            _moveZone.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.pointerId == _joyPointer) EndJoystick();
            });
            _moveZone.RegisterCallback<PointerCancelEvent>(e =>
            {
                if (e.pointerId == _joyPointer) EndJoystick();
            });

            HoldButton("btn-silk", held => GameInput.SetVirtualSilk(held));
            HoldButton("btn-stand", held => GameInput.VirtualStand = held);
            // 「ねらう」は押したまま指をすべらせると、ねらいながら見まわせる（はなすと糸を発射）
            HoldButton("btn-aim", held => GameInput.VirtualAim = held, AimButtonDrag);
            var dash = Q<VisualElement>("btn-dash");
            dash.RegisterCallback<PointerDownEvent>(e =>
            {
                GameInput.VirtualSprint = !GameInput.VirtualSprint;
                dash.EnableInClassList("touch-button--on", GameInput.VirtualSprint);
            });
        }

        void HoldButton(string name, Action<bool> set, Action<Vector2> drag = null)
        {
            var b = Q<VisualElement>(name);
            var last = new Dictionary<int, Vector2>();
            b.RegisterCallback<PointerDownEvent>(e =>
            {
                b.CapturePointer(e.pointerId);
                b.AddToClassList("touch-button--on");
                last[e.pointerId] = e.position;
                set(true);
            });
            if (drag != null)
                b.RegisterCallback<PointerMoveEvent>(e =>
                {
                    if (!b.HasPointerCapture(e.pointerId) || !last.TryGetValue(e.pointerId, out var prev)) return;
                    last[e.pointerId] = e.position;
                    drag((Vector2)e.position - prev);
                });
            EventCallback<PointerUpEvent> up = e =>
            {
                if (b.HasPointerCapture(e.pointerId)) b.ReleasePointer(e.pointerId);
                last.Remove(e.pointerId);
                b.RemoveFromClassList("touch-button--on");
                set(false);
            };
            b.RegisterCallback(up);
            b.RegisterCallback<PointerCancelEvent>(e =>
            {
                b.RemoveFromClassList("touch-button--on");
                set(false);
            });
        }

        /// <summary>
        /// 「ねらう」ボタンを押したまま指をすべらせたとき（画面の点の動き）：カメラを回して、ねらいを動かす。
        /// 左手でスティック、右手でねらうので、もう 1 本の指がなくても見まわせる。
        /// </summary>
        public void AimButtonDrag(Vector2 delta)
        {
            if (!GameInput.VirtualAim) return;
            GameInput.AddLook(new Vector2(delta.x, -delta.y) * AimDragGain);
        }

        /// <summary>「ねらう」ボタンの上で指をすべらせたときの、見まわす速さ（視点エリアのドラッグと同じ）。</summary>
        public const float AimDragGain = 1f;

        /// <summary>スティックを指の位置（touch 要素の座標）に出す。</summary>
        public void BeginJoystick(Vector2 local)
        {
            if (_joyPointer == -1) _joyPointer = int.MaxValue;   // テストなどポインターなしで呼ばれたとき
            _joyCenter = local;
            _joystick.style.left = local.x - JoyRadius;
            _joystick.style.top = local.y - JoyRadius;
            _joystick.style.bottom = StyleKeyword.Auto;
            _joystick.style.right = StyleKeyword.Auto;   // 左ききの配置（右からの位置）でも、指の下に
            _joystick.AddToClassList("joystick--active");
            DragJoystick(local);
        }

        public void DragJoystick(Vector2 local)
        {
            Vector2 d = local - _joyCenter;
            // 指が遠くまで動いたら、スティックごと指についていく
            float follow = JoyMax * 1.5f;
            if (d.magnitude > follow)
            {
                _joyCenter += d.normalized * (d.magnitude - follow);
                _joystick.style.left = _joyCenter.x - JoyRadius;
                _joystick.style.top = _joyCenter.y - JoyRadius;
                d = local - _joyCenter;
            }
            if (d.magnitude > JoyMax) d = d.normalized * JoyMax;
            _knob.style.left = 70 + d.x;
            _knob.style.top = 70 + d.y;
            GameInput.VirtualMove = JoystickValue(new Vector2(d.x, -d.y) / JoyMax);
        }

        /// <summary>スティックのあそび：中心付近の小さなぶれでは動かない（そこから先はなめらかに 0〜1）。</summary>
        public static Vector2 JoystickValue(Vector2 raw)
        {
            const float dead = 0.12f;
            float m = raw.magnitude;
            if (m <= dead) return Vector2.zero;
            float k = Mathf.Clamp01((m - dead) / (1f - dead));
            return raw / m * k;
        }

        public void EndJoystick()
        {
            if (_joyPointer != -1 && _joyPointer != int.MaxValue && _moveZone.HasPointerCapture(_joyPointer))
                _moveZone.ReleasePointer(_joyPointer);
            _joyPointer = -1;
            GameInput.VirtualMove = Vector2.zero;
            _knob.style.left = 70;
            _knob.style.top = 70;
            _joystick.style.left = StyleKeyword.Null;
            _joystick.style.top = StyleKeyword.Null;
            _joystick.style.bottom = StyleKeyword.Null;
            _joystick.style.right = StyleKeyword.Null;
            _joystick.RemoveFromClassList("joystick--active");
        }

        // ------------------------------------------------------------------
        // 画面の大きさ・向きに合わせる
        // ------------------------------------------------------------------
        /// <summary>タッチ端末では UI を大きく、縦長・横長の画面ではレイアウトを詰める。</summary>
        void UpdateScale()
        {
            if (_panel == null || _baseResolution.x <= 0) return;
            Vector2 screen = ScreenSize;
            float aspect = screen.x / Mathf.Max(1f, screen.y);
            float k = 1f;
            if (_touchMode) k = IsPhoneSize(screen) ? 0.6f : 0.84f;   // スマホ / タブレット
            if (SaveSystem.Settings.textSize != 0) k *= 0.86f;                     // 文字を大きく
            var res = new Vector2Int(Mathf.RoundToInt(_baseResolution.x * k), Mathf.RoundToInt(_baseResolution.y * k));
            if (_panel.referenceResolution != res) _panel.referenceResolution = res;
        }

        /// <summary>
        /// スマホの大きさの画面か。細長い画面か、短い辺が 600 ポイントより小さい画面
        /// （iPhone の Safari では、アドレスバーの分だけ見える所が低く、たて長でも縦横の比が 0.6 より大きくなる）。
        /// </summary>
        bool IsPhoneSize(Vector2 screen)
        {
            float aspect = screen.x / Mathf.Max(1f, screen.y);
            if (aspect > 1.75f || aspect < 0.6f) return true;
            float shortSide;
            if (_fakeScreen != null) shortSide = Mathf.Min(screen.x, screen.y);   // まねた画面の大きさは、ポイントで書く
            else
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                shortSide = Mathf.Min(ShakuCssSize(0), ShakuCssSize(1));
#else
                float dpi = Screen.dpi > 1f ? Screen.dpi : 160f;
                shortSide = Mathf.Min(screen.x, screen.y) / Mathf.Max(1f, dpi / 160f);
#endif
            }
            return shortSide > 1f && shortSide < 600f;
        }

        /// <summary>スマホのノッチや角の丸みにボタンが隠れないよう、HUD を内側に寄せる。</summary>
        void UpdateSafeArea(bool force = false)
        {
            _safeTimer -= Time.unscaledDeltaTime;
            if (!force && _safeTimer > 0f) return;
            _safeTimer = 1f;
            var vt = _root?.panel?.visualTree;
            if (vt == null) return;
            float w = vt.layout.width, h = vt.layout.height;
            if (float.IsNaN(w) || w < 1f || float.IsNaN(h) || h < 1f) return;
            Vector4 f;   // 左・上・右・下（画面に対する割合）
#if UNITY_WEBGL && !UNITY_EDITOR
            f = new Vector4(ShakuSafeInset(0), ShakuSafeInset(1), ShakuSafeInset(2), ShakuSafeInset(3));
#else
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1, Screen.width), sh = Mathf.Max(1, Screen.height);
            f = new Vector4(sa.xMin / sw, (sh - sa.yMax) / sh, (sw - sa.xMax) / sw, sa.yMin / sh);
#endif
            if (_fakeScreen != null) f = _fakeSafeArea ?? Vector4.zero;
            var inset = new Vector4(Mathf.Clamp(f.x, 0f, 0.2f) * w, Mathf.Clamp(f.y, 0f, 0.2f) * h,
                                    Mathf.Clamp(f.z, 0f, 0.2f) * w, Mathf.Clamp(f.w, 0f, 0.2f) * h);
            if ((inset - _safeInsets).sqrMagnitude < 0.25f) return;
            _safeInsets = inset;
            _hud.style.left = inset.x;
            _hud.style.top = inset.y;
            _hud.style.right = inset.z;
            _hud.style.bottom = inset.w;
            ApplySafeInsetsToLayers(inset);
        }

        Vector2 _fitHudScreen;
        string _fitHudClasses = "";

        /// <summary>
        /// 低い画面やノッチのある画面で、HUD の物が重ならないようにする（USS の決まった位置で重なるときだけ動かす）。
        /// ・場所の名前は、目標のパネルのすぐ下へ
        /// ・操作説明は、場所の名前の下へ。タッチのボタンにかかるなら小さく
        /// ・チュートリアルのカードは、ミニマップにかかるなら小さく
        /// 画面の大きさや向きが変わったら、いったん USS の位置にもどして、はかりなおす。
        /// </summary>
        void FitHud()
        {
            var vt = _root?.panel?.visualTree;
            if (vt == null || _hud == null) return;
            var scr = new Vector2(vt.layout.width, vt.layout.height);
            string cls = (IsPortrait ? "p" : "") + (IsShort ? "s" : "") + (_touchMode ? "t" : "") + SaveSystem.Settings.textSize + _safeInsets;
            if (scr != _fitHudScreen || cls != _fitHudClasses)
            {
                _fitHudScreen = scr;
                _fitHudClasses = cls;
                if (_areaName != null) _areaName.style.top = StyleKeyword.Null;
                if (_help != null)
                {
                    _help.style.top = StyleKeyword.Null;
                    _help.style.scale = StyleKeyword.Null;
                }
                if (_tutorialCard != null) _tutorialCard.style.scale = StyleKeyword.Null;
                return;
            }
            var obj = _hud.Q("objectives");
            bool objShown = obj != null && obj.resolvedStyle.display != DisplayStyle.None && obj.layout.height > 1f;
            if (objShown && _areaName != null && _areaName.layout.height > 1f && _areaName.parent == obj.parent)
            {
                float want = obj.layout.yMax + 4f;
                if (_areaName.layout.y < want - 0.5f) _areaName.style.top = want;
            }
            if (_help != null && _help.layout.height > 1f && _help.parent == _hud)
            {
                Rect hr = _help.layout;
                Rect below = Rect.zero;
                if (_areaName != null && _areaName.parent == _hud && !string.IsNullOrEmpty(_areaName.text)) below = _areaName.layout;
                if (objShown && obj.parent == _hud && obj.layout.yMax > below.yMax) below = obj.layout;
                if (below.height > 1f && hr.Overlaps(below)) _help.style.top = below.yMax + 6f;
                // タッチのボタン・丸ボタンにかかるなら、左上をそのままに小さく
                Rect hw = _help.worldBound;
                float s = 1f;
                hw.size = new Vector2(_help.layout.width, _help.layout.height);
                foreach (var b in _hud.Query(className: "touch-button").ToList().Concat(_hud.Query(className: "round-button").ToList()))
                {
                    if (b.resolvedStyle.display == DisplayStyle.None || b.worldBound.width < 1f || !VisibleInTree(b)) continue;
                    Rect bw = b.worldBound;
                    if (!hw.Overlaps(bw)) continue;
                    float sx = (bw.xMin - hw.xMin - 6f) / hw.width, sy = (bw.yMin - hw.yMin - 6f) / hw.height;
                    s = Mathf.Min(s, Mathf.Max(sx, sy));
                }
                s = Mathf.Clamp(s, 0.55f, 1f);
                _help.style.transformOrigin = new TransformOrigin(0f, 0f);
                _help.style.scale = s < 0.999f ? new Scale(new Vector3(s, s, 1f)) : new StyleScale(StyleKeyword.Null);
            }
            if (_tutorialCard != null && _tutorialCard.layout.width > 1f)
            {
                var mm = _hud.Q("minimap");
                float s = 1f;
                if (mm != null && mm.resolvedStyle.display != DisplayStyle.None && mm.layout.width > 1f)
                {
                    // カードは画面のまん中にあるので、上のまん中を中心に小さくする
                    Rect cw = _tutorialCard.worldBound;
                    float cx = cw.center.x;
                    float halfW = _tutorialCard.layout.width * 0.5f;
                    Rect m = mm.worldBound;
                    bool below = m.yMax < cw.yMin;
                    if (!below && cx + halfW > m.xMin - 6f && cx < m.xMin) s = Mathf.Min(s, (m.xMin - 6f - cx) / halfW);
                }
                s = Mathf.Clamp(s, 0.6f, 1f);
                _tutorialCard.style.transformOrigin = new TransformOrigin(Length.Percent(50f), 0f);
                _tutorialCard.style.scale = s < 0.999f ? new Scale(new Vector3(s, s, 1f)) : new StyleScale(StyleKeyword.Null);
            }
        }

        static bool VisibleInTree(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent)
                if (p.resolvedStyle.display == DisplayStyle.None || p.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        List<VisualElement> _safePadded;

        /// <summary>
        /// 地図・メニュー・図鑑などのウィンドウ（と読み込みの画面）も、ノッチ・ホームバーに隠れない所に出す。
        /// 暗い背景は画面いっぱいのまま、中身だけを内側へ（padding）。画面のふちに付く物（おしらせ・写真モードのボタン・タイトルの説明）は margin で内側へ。
        /// </summary>
        void ApplySafeInsetsToLayers(Vector4 inset)
        {
            if (_safePadded == null)
            {
                _safePadded = _root.Query(className: "overlay").ToList();
                if (_loading != null) _safePadded.Add(_loading);
            }
            foreach (var e in _safePadded)
            {
                e.style.paddingLeft = inset.x;
                e.style.paddingTop = inset.y;
                e.style.paddingRight = inset.z;
                e.style.paddingBottom = inset.w;
            }
            void Margins(VisualElement e, bool top, bool bottom)
            {
                if (e == null) return;
                e.style.marginLeft = inset.x;
                e.style.marginRight = inset.z;
                if (top) e.style.marginTop = inset.y;
                if (bottom) e.style.marginBottom = inset.w;
            }
            Margins(_toasts, true, false);
            Margins(_root.Q("version"), true, true);
            Margins(_photoBar, false, true);
            Margins(_photoHint, false, true);
            _root.Query(className: "title-hint").ForEach(e => Margins(e, false, true));
        }

        /// <summary>いまの UI の基準解像度（テスト用）。</summary>
        public Vector2Int ReferenceResolution => _panel != null ? _panel.referenceResolution : Vector2Int.zero;

        void UpdateLayoutClasses()
        {
            var vt = _root?.panel?.visualTree;
            if (vt == null) return;
            float w = vt.layout.width, h = vt.layout.height;
            if (float.IsNaN(w) || w < 1f || float.IsNaN(h) || h < 1f) return;
            bool portrait = h > w * 1.05f;
            bool shortScreen = !portrait && h < 760f;
            _root.EnableInClassList("portrait", portrait);
            _root.EnableInClassList("short", shortScreen);
            _root.EnableInClassList("compact", portrait || shortScreen);
            _root.EnableInClassList("touch-ui", _touchMode);
        }

        public bool IsPortrait => _root != null && _root.ClassListContains("portrait");
        public bool IsShort => _root != null && _root.ClassListContains("short");
        public bool IsCompact => _root != null && _root.ClassListContains("compact");
        public bool IsRotateHintVisible => _rotateHint != null && !_rotateHint.ClassListContains("hidden");

        // ------------------------------------------------------------------
        // 毎フレーム
        // ------------------------------------------------------------------
        /// <summary>進めないときに、なぜ進めないかを短く伝える。</summary>
        public static string BlockedMessage(string reason, bool canDropSilk, string silkKey)
        {
            switch (reason)
            {
                case "water": return "水の中へは入れない";
                case "cliff":
                case "nothing-ahead":
                case "no-drop":
                case "edge-invalid":
                    return canDropSilk ? $"がけになっている。{silkKey} で糸を出せばおりられる" : "この先はがけになっている";
                case "overhang": return "上がつっかえて進めない";
                case "outside": return "この先は遠すぎて行けない";
                default: return "この先へは進めないみたい";
            }
        }

        public void TickHud(bool playing)
        {
            using var prof = s_Hud.Auto();   // 処理時間の計測（パフォーマンスの調整用）
            if (!EnsureBound()) return;
            bool touch = ForceTouch ?? (GameInput.TouchDetected || Application.isMobilePlatform);
            if (touch != _touchMode)
            {
                _touchMode = touch;
                _lastHelpDevice = "";
                _howtoDevice = "";
                if (!touch) EndJoystick();
                SetHelpVisible(_helpVisible);
            }
            UpdateScale();
            UpdateLayoutClasses();
            UpdateSafeArea();
            FitHud();
            if (IsLoadingVisible)
            {
                _tipTimer += Time.unscaledDeltaTime;
                if (_tipTimer > 4.5f) NextTip();
            }
            _touch.style.display = _touchMode && playing ? DisplayStyle.Flex : DisplayStyle.None;
            // タッチのボタンは、しばらくさわらないと、うすく（景色のじゃまをしない）
            if (_joyPointer != -1 || GameInput.Move.sqrMagnitude > 0.01f) _touchActiveAt = Time.unscaledTime;
            _touch.EnableInClassList("touch--idle", Time.unscaledTime - _touchActiveAt > 6f);
            UpdateTutorialGuide(playing);
            UpdateSleepLabel(playing);
            UpdatePendingTap();
            if (_caption != null && Time.unscaledTime > _captionUntil) _caption.RemoveFromClassList("caption--show");
            if (_modes != null)
            {
                string m = ModesText;
                if (_modes.text != m) _modes.text = m;
                _modes.EnableInClassList("modes--show", playing && m.Length > 0);
            }
            _toasts.EnableInClassList("toasts--overlay", AnyOverlayOpen);   // 画面が開いている間は、遊んでいる所のおしらせをかくす
            if (IsMapOpen && (GameInput.PrevTabPressed || GameInput.NextTabPressed)) CycleAreaMap(GameInput.NextTabPressed ? 1 : -1);
            else if (IsMapOpen && GameInput.MapZoomStep != 0) SetMapZoom(_mapZoom * (GameInput.MapZoomStep > 0 ? 1.5f : 1f / 1.5f));
            else if (IsMapOpen && _mapZoom > 1.001f && GameInput.Look.sqrMagnitude > 1e-4f)
            {
                // 拡大した地図は、右スティック（Q・R・右ドラッグ）でも動かせる
                Vector2 lk = GameInput.Look;
                PanMap(_mapOrigin + new Vector2(lk.x, -lk.y) * (0.004f / _mapZoom));
            }
            else if (IsCollectionOpen && (GameInput.PrevTabPressed || GameInput.NextTabPressed)) CycleCollectionTab(GameInput.NextTabPressed ? 1 : -1);

            // 縦向きのスマホでは、横向きをすすめる（数秒だけ）
            bool phonePortrait = _touchMode && IsPortrait && ScreenSize.x < ScreenSize.y * 0.75f;
            if (!phonePortrait) _rotateTimer = 0f;
            else if (playing) _rotateTimer += Time.unscaledDeltaTime;
            _rotateHint.EnableInClassList("hidden", !(phonePortrait && playing && _rotateTimer < 6f));
            // 地図の大きさ：形が変わったという知らせが来ないこともあるので、開いている間は毎フレームたしかめる（変わらなければ何もしない）
            if (IsMapOpen) FitBigMap();

            if (!playing) return;

            BuildHelp();
            if (_helpTimer >= 0f)
            {
                _helpTimer += Time.unscaledDeltaTime;
                if (_helpTimer > 40f && _helpVisible)
                {
                    SetHelpVisible(false);
                    _helpTimer = -999f;
                }
            }
            if (_touchMode && _helpVisible && _helpTimer > 12f) SetHelpVisible(false);

            // 次の見出しが待っているときは、今の見出しを少し早めに切りあげる
            float bannerEnd = _bannerQueue.Count > 0 ? Mathf.Min(_bannerUntil, _bannerShownAt + 3f) : _bannerUntil;
            if (_banner.ClassListContains("banner--show") && Time.unscaledTime > bannerEnd)
            {
                _banner.RemoveFromClassList("banner--show");
                if (_bannerQueue.Count > 0)
                {
                    var next = _bannerQueue.Dequeue();
                    _banner.schedule.Execute(() => ShowBannerText(next.sub, next.title, next.desc)).StartingIn(450);
                }
            }
            if (IsCreatureCardVisible && Time.unscaledTime > _creatureUntil)
            {
                _creatureCard.RemoveFromClassList("creature-card--show");
                _creatureCard.pickingMode = PickingMode.Ignore;
            }

            UpdateMinimap();
            RefreshCounts();
            if (IsMapOpen) LayoutBigMap();

            // 糸をねらう照準
            bool aiming = _worm != null && _worm.IsAiming;
            _reticle.EnableInClassList("hidden", !aiming);
            if (aiming)
            {
                _reticle.EnableInClassList("reticle--ok", _worm.AimValid);
                _reticle.EnableInClassList("reticle--far", !_worm.AimValid);
                _reticleText.text = _worm.AimValid ? $"{KeyName("aim")}をはなすと糸を発射" : _worm.AimProblem;
                if (_touchMode && GameInput.VirtualAim) _reticleText.text += "\n（指をすべらせると、見まわせる）";
            }
            // オートセーブの表示
            _saveIndicator.EnableInClassList("save-indicator--show", Time.unscaledTime < _saveShowUntil);
            // タッチの「糸」ボタンには、いま押すとどうなるかを出す（使えないときは、うすく。使いどきは、目立たせる）
            if (_silkLabel != null && _worm != null)
            {
                var (top, main, st) = SilkButton(_worm.IsReeling, _worm.State == InchwormController.Mode.Hang, _worm.IsFalling,
                    _worm.CanCatchWithSilk, _worm.CanDropSilk, _worm.OnSteepSurface, _worm.CanHop || _worm.IsCoiling);
                if (_silkLabel.text != main)
                {
                    _silkLabel.text = main;
                    _silkLabel.EnableInClassList("touch-label-word", main.Length > 1);
                }
                if (_silkTop != null && _silkTop.text != top)
                {
                    _silkTop.text = top;
                    _silkTop.style.display = string.IsNullOrEmpty(top) ? DisplayStyle.None : DisplayStyle.Flex;
                }
                _silkButton?.EnableInClassList("touch-button--idle", st == 0);
                _silkButton?.EnableInClassList("touch-button--ready", st == 2);
            }

            // 今いる場所の名前
            if (_worm != null)
            {
                string place = "";
                Vector3 p = _worm.CenterPosition;
                foreach (var lm in MapArea.Landmarks)
                {
                    if (_collect != null && !_collect.IsDiscovered(lm.id)) continue;
                    if (Vector2.Distance(new Vector2(p.x, p.z), lm.position) < lm.radius + 2f) place = "◆ " + lm.name;
                }
                if (_areaName.text != place) _areaName.text = place;

                // 状況に応じたヒント
                if (_worm.IsReeling)
                    SetPrompt(KeyName("silk"), "はなす");
                else if (_worm.IsSwimming)
                    SetPrompt("", "スティックで、岸や浮いた葉まで泳ぐ");
                else if (_worm.IsHopping)
                    SetPrompt("", "");
                else if (_worm.IsFalling && !_worm.CanCatchWithSilk)
                    SetPrompt(KeyName("stand"), "押しつづけると、体を広げて、ふわっと");
                else if (_worm.IsFalling)
                    SetPrompt(KeyName("silk"), "糸を出してつかまる");
                else if (_worm.State == InchwormController.Mode.Hang)
                    SetPrompt(KeyName("silk"), "長押しで糸をのぼる　／　" + KeyName("sprint") + " ではやく　／　" + KeyName("stand") + " で糸を切る");
                else if (_worm.IsAiming)
                    SetPrompt("", "");
                else if (_worm.OnSteepSurface && !_worm.CanDropSilk)
                    SetPrompt(KeyName("silk"), "はなれて落ちる");
                else if (_worm.CanDropSilk)
                    SetPrompt(KeyName("silk"), "糸を出してぶら下がる");
                else if (!string.IsNullOrEmpty(GateHint))
                    SetPrompt("", GateHint);
                else if (_worm.IsBlocked && GameInput.Move.sqrMagnitude > 0.1f)
                    SetPrompt("", BlockedMessage(_worm.BlockReason, _worm.CanDropSilk, KeyName("silk")));
                else
                    SetPrompt("", "");
            }
        }
    }
}
