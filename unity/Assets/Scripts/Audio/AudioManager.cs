using UnityEngine;

namespace Shakutori
{
    /// <summary>BGM・環境音・効果音。音素材は tools/make_audio.py で合成したもの。</summary>
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }

        public AudioClip music;          // 森の BGM
        public AudioClip musicRiver;     // 川辺の BGM
        public AudioClip musicPark;      // 公園の BGM
        public AudioClip ambience;
        public AudioClip[] steps;
        public AudioClip collect;
        public AudioClip discover;
        public AudioClip click;
        public AudioClip silk;
        public AudioClip land;
        public AudioClip complete;
        public AudioClip riverAmbience;
        public AudioClip creature;
        public AudioClip travel;
        public AudioClip unlock;
        public AudioClip caw;
        public AudioClip fall;
        public AudioClip splash;
        public AudioClip rare;
        public AudioClip chirp;
        public AudioClip croak;
        public AudioClip parkAmbience;   // 公園の環境音
        public AudioClip musicMountain;      // 山の BGM
        public AudioClip mountainAmbience;   // 山の環境音（高い所の風・遠くの鳥）
        public AudioClip musicHut;           // 山小屋の BGM
        public AudioClip hutAmbience;        // 山小屋の中の空気（しずかな部屋・かべごしの風）
        public AudioClip musicCoast;         // 海辺の BGM
        public AudioClip coastAmbience;      // 海辺の環境音（遠くの波・海風・カモメ）
        public AudioClip musicShrine;        // 神社の BGM
        public AudioClip shrineAmbience;     // 神社の環境音（杉の森の風・ヒグラシ・スズムシ・遠くのカラス）
        public AudioClip musicNight;         // 夜の森の BGM
        public AudioClip nightAmbience;      // 夜の森の環境音（虫の声の合唱・夜風・遠くのフクロウ）
        public AudioClip musicXmas;          // クリスマス村の BGM
        public AudioClip xmasAmbience;       // クリスマス村の環境音（雪の夜の風・遠くのそりの鈴・コマドリ）
        /// <summary>エリアの音（場所で聞こえるループと、できごとの音）。名前でさがす。</summary>
        public AudioClip[] areaClips = new AudioClip[0];

        public AudioClip AreaClip(string name)
        {
            foreach (var c in areaClips)
                if (c != null && c.name == name) return c;
            return null;
        }

        /// <summary>音を出せるようになったか（ブラウザでは、最初のクリックのあと）。</summary>
        public bool Started => _started;

        /// <summary>足もとの種類（足音の高さや大きさが変わる）。</summary>
        public enum Surface { Ground, Wood, Stone, Leaf, Creature, Moss, Sand, Metal }

        float _waterNear = 1f;
        float _duckUntil;

        AudioSource _music, _amb, _amb2, _amb3, _amb4, _amb5, _amb6, _amb7, _amb8, _amb9;
        AudioSource _musicOut;        // 前のエリアの曲（ゆっくり小さくなって止まる）
        string _area = "forest";
        float _ambMix;   // 0 = 森, 1 = 川
        float _ambMixTarget;
        float _parkMix, _parkMixTarget;   // 1 = 公園
        float _mtnMix, _mtnMixTarget;     // 1 = 山
        float _hutMix, _hutMixTarget;     // 1 = 山小屋
        float _coastMix, _coastMixTarget; // 1 = 海辺
        float _shrineMix, _shrineMixTarget; // 1 = 神社
        float _nightMix, _nightMixTarget;   // 1 = 夜の森
        float _xmasMix, _xmasMixTarget;     // 1 = クリスマス村
        AudioSource[] _sfx;
        int _next;
        float _musicTarget, _ambTarget;
        bool _started;

        void Awake()
        {
            Instance = this;
            _music = gameObject.AddComponent<AudioSource>();
            _music.loop = true;
            _music.playOnAwake = false;
            _music.volume = 0f;
            _musicOut = gameObject.AddComponent<AudioSource>();
            _musicOut.loop = true;
            _musicOut.playOnAwake = false;
            _musicOut.volume = 0f;
            _amb = gameObject.AddComponent<AudioSource>();
            _amb.loop = true;
            _amb.playOnAwake = false;
            _amb.volume = 0f;
            _amb2 = gameObject.AddComponent<AudioSource>();
            _amb2.loop = true;
            _amb2.playOnAwake = false;
            _amb2.volume = 0f;
            _amb3 = gameObject.AddComponent<AudioSource>();
            _amb3.loop = true;
            _amb3.playOnAwake = false;
            _amb3.volume = 0f;
            _amb4 = gameObject.AddComponent<AudioSource>();
            _amb4.loop = true;
            _amb4.playOnAwake = false;
            _amb4.volume = 0f;
            _amb5 = gameObject.AddComponent<AudioSource>();
            _amb5.loop = true;
            _amb5.playOnAwake = false;
            _amb5.volume = 0f;
            _amb6 = gameObject.AddComponent<AudioSource>();
            _amb6.loop = true;
            _amb6.playOnAwake = false;
            _amb6.volume = 0f;
            _amb7 = gameObject.AddComponent<AudioSource>();
            _amb7.loop = true;
            _amb7.playOnAwake = false;
            _amb7.volume = 0f;
            _amb8 = gameObject.AddComponent<AudioSource>();
            _amb8.loop = true;
            _amb8.playOnAwake = false;
            _amb8.volume = 0f;
            _amb9 = gameObject.AddComponent<AudioSource>();
            _amb9.loop = true;
            _amb9.playOnAwake = false;
            _amb9.volume = 0f;
            _sfx = new AudioSource[8];
            for (int i = 0; i < _sfx.Length; i++)
            {
                _sfx[i] = gameObject.AddComponent<AudioSource>();
                _sfx[i].playOnAwake = false;
            }
        }

        /// <summary>ブラウザはユーザー操作のあとでないと音を出せないので、最初のクリックで呼ぶ。</summary>
        public void StartMusic()
        {
            if (_started) return;
            _started = true;
            var clip = MusicFor(_area);
            if (clip != null) { _music.clip = clip; _music.Play(); }
            if (ambience != null) { _amb.clip = ambience; _amb.Play(); }
            if (riverAmbience != null) { _amb2.clip = riverAmbience; _amb2.Play(); }
            if (parkAmbience != null) { _amb3.clip = parkAmbience; _amb3.Play(); }
            if (mountainAmbience != null) { _amb4.clip = mountainAmbience; _amb4.Play(); }
            if (hutAmbience != null) { _amb5.clip = hutAmbience; _amb5.Play(); }
            if (coastAmbience != null) { _amb6.clip = coastAmbience; _amb6.Play(); }
            if (shrineAmbience != null) { _amb7.clip = shrineAmbience; _amb7.Play(); }
            if (nightAmbience != null) { _amb8.clip = nightAmbience; _amb8.Play(); }
            if (xmasAmbience != null) { _amb9.clip = xmasAmbience; _amb9.Play(); }
        }

        /// <summary>エリアの BGM（なければ森の曲）。</summary>
        public AudioClip MusicFor(string areaId)
        {
            AudioClip c = areaId == "river" ? musicRiver : areaId == "park" ? musicPark : areaId == "mountain" ? musicMountain : areaId == "hut" ? musicHut
                        : areaId == "coast" ? musicCoast : areaId == "shrine" ? musicShrine : areaId == "night" ? musicNight
                        : areaId == "xmas" ? musicXmas : null;
            return c != null ? c : music;
        }

        /// <summary>いま流している BGM（テスト用）。</summary>
        public AudioClip CurrentMusic => _music != null ? _music.clip : null;

        /// <summary>エリアに合わせて BGM と環境音を切り替える（ゆっくりクロスフェード）。</summary>
        public void SetArea(string areaId)
        {
            _area = areaId;
            _ambMixTarget = areaId == "river" ? 1f : 0f;
            _parkMixTarget = areaId == "park" ? 1f : 0f;
            _mtnMixTarget = areaId == "mountain" ? 1f : 0f;
            _hutMixTarget = areaId == "hut" ? 1f : 0f;
            _coastMixTarget = areaId == "coast" ? 1f : 0f;
            _shrineMixTarget = areaId == "shrine" ? 1f : 0f;
            _nightMixTarget = areaId == "night" ? 1f : 0f;
            _xmasMixTarget = areaId == "xmas" ? 1f : 0f;
            var clip = MusicFor(areaId);
            if (_music == null || clip == null || _music.clip == clip) return;
            if (!_started)
            {
                _music.clip = clip;   // 音が出せるようになったら、この曲から
                return;
            }
            // いまの曲は、うしろでゆっくり小さくして止める。新しい曲は、はじめから小さく入れる
            (_music, _musicOut) = (_musicOut, _music);
            _music.clip = clip;
            _music.volume = 0f;
            _music.Play();
        }

        void Update()
        {
            var s = SaveSystem.Settings;
            _musicTarget = s.music * 0.55f;
            _ambTarget = Mathf.Clamp01(s.ambience) * 0.5f;
            float k = ShakuMath.DampFactor(1.2f, Time.unscaledDeltaTime);
            // ファンファーレの間は BGM を少し下げる。メニューや図鑑を開いている間も、少し小さく
            float duck = Time.unscaledTime < _duckUntil ? 0.35f : 1f;
            if (MenuOpen) duck *= 0.55f;
            // タブにもどったときは、0.8 秒で少しずつ
            float back = Mathf.Clamp01((Time.unscaledTime - _resumeAt) / 0.8f);
            duck *= back;
            _ambTarget *= back;
            // 水の中では、こもった音に
            if (_lp == null && _music != null) _lp = _music.gameObject.GetComponent<AudioLowPassFilter>() ?? _music.gameObject.AddComponent<AudioLowPassFilter>();
            if (_lp != null)
            {
                float want = Muffled ? 900f : 22000f;
                _lp.cutoffFrequency = Mathf.Lerp(_lp.cutoffFrequency, want, ShakuMath.DampFactor(4f, Time.unscaledDeltaTime));
            }
            _music.volume = Mathf.Lerp(_music.volume, _started ? _musicTarget * duck : 0f, k);
            if (_musicOut.isPlaying)
            {
                _musicOut.volume = Mathf.MoveTowards(_musicOut.volume, 0f, Time.unscaledDeltaTime * 0.6f);
                if (_musicOut.volume <= 0.001f) _musicOut.Stop();
            }
            _ambMix = Mathf.MoveTowards(_ambMix, _ambMixTarget, Time.unscaledDeltaTime * 0.5f);
            _parkMix = Mathf.MoveTowards(_parkMix, _parkMixTarget, Time.unscaledDeltaTime * 0.5f);
            _mtnMix = Mathf.MoveTowards(_mtnMix, _mtnMixTarget, Time.unscaledDeltaTime * 0.5f);
            _hutMix = Mathf.MoveTowards(_hutMix, _hutMixTarget, Time.unscaledDeltaTime * 0.5f);
            _coastMix = Mathf.MoveTowards(_coastMix, _coastMixTarget, Time.unscaledDeltaTime * 0.5f);
            _shrineMix = Mathf.MoveTowards(_shrineMix, _shrineMixTarget, Time.unscaledDeltaTime * 0.5f);
            _nightMix = Mathf.MoveTowards(_nightMix, _nightMixTarget, Time.unscaledDeltaTime * 0.5f);
            _xmasMix = Mathf.MoveTowards(_xmasMix, _xmasMixTarget, Time.unscaledDeltaTime * 0.5f);
            _amb.volume = Mathf.Lerp(_amb.volume, _started ? _ambTarget * (1f - _ambMix) * (1f - _parkMix) * (1f - _mtnMix) * (1f - _hutMix) * (1f - _coastMix) * (1f - _shrineMix) * (1f - _nightMix) * (1f - _xmasMix) : 0f, k);
            _amb9.volume = Mathf.Lerp(_amb9.volume, _started ? _ambTarget * 1.05f * _xmasMix : 0f, k);
            _amb8.volume = Mathf.Lerp(_amb8.volume, _started ? _ambTarget * 1.05f * _nightMix : 0f, k);
            _amb7.volume = Mathf.Lerp(_amb7.volume, _started ? _ambTarget * 1.05f * _shrineMix : 0f, k);
            _amb6.volume = Mathf.Lerp(_amb6.volume, _started ? _ambTarget * 1.05f * _coastMix : 0f, k);
            _amb5.volume = Mathf.Lerp(_amb5.volume, _started ? _ambTarget * 0.9f * _hutMix : 0f, k);
            _amb4.volume = Mathf.Lerp(_amb4.volume, _started ? _ambTarget * 1.05f * _mtnMix : 0f, k);
            _amb3.volume = Mathf.Lerp(_amb3.volume, _started ? _ambTarget * 1.05f * _parkMix : 0f, k);
            _amb2.volume = Mathf.Lerp(_amb2.volume, _started ? _ambTarget * 1.1f * _ambMix * Mathf.Lerp(0.5f, 1.25f, _waterNear) : 0f, k);
        }

        public void Play(AudioClip clip, float volume = 1f, float pitch = 1f)
        {
            if (clip == null) return;
            var src = _sfx[_next];
            _next = (_next + 1) % _sfx.Length;
            src.pitch = pitch;
            src.volume = volume * SaveSystem.Settings.sfx;
            src.PlayOneShot(clip);
        }

        public void Step(bool head) => Step(head, Surface.Ground);

        /// <summary>足もとの物の名前とレイヤーから、足音の種類を決める。</summary>
        public static Surface Classify(string objectName, int layer)
        {
            if (layer == ShakuConst.CreatureLayer) return Surface.Creature;
            if (string.IsNullOrEmpty(objectName)) return Surface.Ground;
            string n = objectName;
            if (n.Contains("JungleGym") || n.Contains("Slide") || n.Contains("Swing") || n.Contains("Lamp") || n.Contains("SeesawBase")) return Surface.Metal;
            if (n.Contains("SandMound") || n.Contains("SandCastle")) return Surface.Sand;
            if (n.Contains("Rock") || n.Contains("Stone") || n.Contains("Pebble") || n.Contains("Marble")) return Surface.Stone;
            // 海辺：磯の岩・貝がら・ガラスは、かたい音。ビーチサンダルは、やわらかい。流木は木。砂浜は、しゃりしゃり
            if (n.StartsWith("Coast_"))
            {
                if (n.Contains("Sandal") || n.Contains("Wrack") || n.Contains("Kelp")) return Surface.Moss;
                if (n.Contains("Driftwood")) return Surface.Wood;
                return Surface.Stone;
            }
            if (n.StartsWith("Terrain_") && Areas.Current == Areas.Coast) return Surface.Sand;
            if (n.Contains("Fungus") || n.Contains("PaperPlane")) return Surface.Leaf;
            if (n.Contains("Park_Block")) return Surface.Wood;
            // 山小屋：床板と家具は木（ストーブ・やかん・バケツは金属、ラグやマット・ベッドは、やわらかい）
            if (n.StartsWith("Hut_"))
            {
                if (n.Contains("Stove") || n.Contains("Kettle") || n.Contains("Bucket") || n.Contains("Lamp")) return Surface.Metal;
                if (n.Contains("Rug") || n.Contains("Mat") || n.Contains("Bunk") || n.Contains("Backpack") || n.Contains("Boots")) return Surface.Moss;
                return Surface.Wood;
            }
            if (n.StartsWith("Terrain_") && Areas.Current == Areas.Hut) return Surface.Wood;
            if (n.Contains("Leaf") || n.Contains("Lily") || n.Contains("Mushroom") || n.Contains("Fern") || n.Contains("Moss")) return Surface.Leaf;
            if (n.Contains("Trunk") || n.Contains("Stump") || n.Contains("Log") || n.Contains("Root") || n.Contains("Branch")
                || n.Contains("Twig") || n.Contains("Pine") || n.Contains("Acorn") || n.Contains("Bark") || n.Contains("Wood")) return Surface.Wood;
            return Surface.Ground;
        }

        /// <summary>足音。木は低くこもり、石は高く硬く、葉っぱは軽く、いきものの上はやわらかく。</summary>
        public void Step(bool head, Surface surface) => Step(head, surface, 1f);

        /// <summary>loudness：はやくで大きく、ゆっくり・いきものの近くでは小さく。</summary>
        public void Step(bool head, Surface surface, float loudness) => Step(head, surface, loudness, false);

        /// <summary>echo = true なら、丸太や土管の中のように、少しおくれて小さくひびく。</summary>
        public void Step(bool head, Surface surface, float loudness, bool echo)
        {
            if (steps == null || steps.Length == 0) return;
            // 胸脚（頭）は「とん」と高く、腹脚（尾）は「ぺた」と低く小さく（2 段の歩き方が、耳でもわかる）
            float vol = (head ? 0.38f : 0.22f) * Mathf.Clamp(loudness, 0.3f, 1.6f);
            float pitch = Random.Range(0.94f, 1.1f) * (head ? 1.16f : 0.84f);
            AudioClip clip = steps[Random.Range(0, steps.Length)];
            switch (surface)
            {
                case Surface.Wood: pitch *= 0.78f; vol *= 1.1f; break;
                case Surface.Stone: pitch *= 1.3f; vol *= 0.9f; break;
                case Surface.Leaf: pitch *= 1.12f; vol *= 1.25f; break;
                case Surface.Creature: pitch *= 0.85f; vol *= 0.6f; break;
                case Surface.Moss: pitch *= 0.85f; vol *= 0.5f; break;   // 苔の上は、やわらかく小さい
                case Surface.Sand:
                    // 砂は、しゃりしゃり
                    var sand = AreaClip("sand_step");
                    if (sand != null) { clip = sand; vol *= 0.9f; }
                    break;
                case Surface.Metal:
                    // ジャングルジム・すべり台：ちん、と金属の音
                    pitch *= 1.35f;
                    Play(AreaClip("ting"), vol * 0.35f, Random.Range(0.95f, 1.1f));
                    break;
            }
            Play(clip, vol, pitch);
            // 腹脚は 2 対あるので、少しおくれて、もう一度小さく「ぺた」
            if (!head && clip != null)
            {
                var src2 = _sfx[_next];
                _next = (_next + 1) % _sfx.Length;
                src2.clip = clip;
                src2.pitch = pitch * 0.94f;
                src2.volume = vol * 0.55f * SaveSystem.Settings.sfx;
                src2.PlayDelayed(0.045f);
            }
            if (echo && clip != null)
            {
                // 少しおくれて、こもった音がひびく
                var src = _sfx[_next];
                _next = (_next + 1) % _sfx.Length;
                src.clip = clip;
                src.pitch = pitch * 0.9f;
                src.volume = vol * 0.4f * SaveSystem.Settings.sfx;
                src.PlayDelayed(0.11f);
            }
        }

        /// <summary>川の音の近さ（0 = 遠い、1 = すぐそば）。川辺では水に近いほど水音が大きい。</summary>
        public void SetWaterNearness(float k) => _waterNear = Mathf.Clamp01(k);

        /// <summary>しばらく BGM を下げる。</summary>
        public void Duck(float seconds) => _duckUntil = Mathf.Max(_duckUntil, Time.unscaledTime + seconds);

        /// <summary>いきものの声が聞こえた（字幕の文と、聞こえた大きさ）。設定の「字幕」で、画面に出す。</summary>
        public static event System.Action<string, float> Heard;
        /// <summary>メニュー・図鑑を開いている（BGM を少し小さくする。GameManager が毎フレーム入れる）。</summary>
        public static bool MenuOpen { get; set; }
        /// <summary>水の中・泳いでいる（BGM を、こもった音にする。GameManager が毎フレーム入れる）。</summary>
        public static bool Muffled { get; set; }
        float _resumeAt = -99f;          // タブにもどった時刻（音を、少しずつもどす）
        AudioLowPassFilter _lp, _lpOut;

        /// <summary>地図・図鑑を開く・とじる音（紙をめくるような、軽い音）。</summary>
        public void Page(bool open) => Play(click, 0.42f, open ? 1.28f : 0.92f);
        /// <summary>写真のシャッター音。</summary>
        public void Shutter()
        {
            Play(click, 0.75f, 1.7f);
            Play(land, 0.25f, 1.9f);
        }
        /// <summary>タブにもどったとき：BGM と環境音を、少しずつもどす。</summary>
        public void FadeInFromPause() => _resumeAt = Time.unscaledTime;

        /// <summary>図鑑でえらんだいきものの声（鳴くいきものだけ）。鳴いたら true。</summary>
        public bool CallOf(string id, float volume)
        {
            switch (id)
            {
                case "sparrow": case "robin": case "shimaenaga": case "raichou": Chirp(volume); return true;
                case "frog": Croak(volume); return true;
                case "crow": case "flamingo": Caw(volume); return true;
                case "kamome": Gull(volume); return true;
                case "nakiusagi": Pika(volume); return true;
                case "tsubame": Swallow(volume); return true;
                case "nezumi": Squeak(volume); return true;
                case "higurashi": Higurashi(volume); return true;
            }
            return false;
        }
        static void Hear(string text, float volume) => Heard?.Invoke(text, volume);

        public void Chirp(float volume) { Play(chirp, volume, Random.Range(0.92f, 1.12f)); Hear("小鳥のさえずり", volume); }
        public void Croak(float volume) { Play(croak, volume, Random.Range(0.9f, 1.08f)); Hear("カエル「ケロケロ」", volume); }
        /// <summary>ナキウサギの「ピチッ」。</summary>
        public void Pika(float volume) { Play(AreaClip("pika"), volume, Random.Range(0.95f, 1.08f)); Hear("ナキウサギ「ピチッ」", volume); }
        /// <summary>ツバメの「チュビチュビ…」。</summary>
        public void Swallow(float volume) { Play(AreaClip("swallow"), volume, Random.Range(0.95f, 1.08f)); Hear("ツバメ「チュピッ」", volume); }
        /// <summary>ネズミの「チュッ」。</summary>
        public void Squeak(float volume) { Play(AreaClip("squeak"), volume, Random.Range(0.92f, 1.1f)); Hear("ネズミ「チュッ」", volume); }
        /// <summary>ヒグラシの「カナカナカナ…」。</summary>
        public void Higurashi(float volume) { Play(AreaClip("higurashi"), volume, Random.Range(0.96f, 1.04f)); Hear("ヒグラシ「カナカナ」", volume); }

        public void Collect(int count) => Play(collect, 0.8f, 1f + Mathf.Min(count % 8, 7) * 0.025f);
        public void Discover() => Play(discover, 0.9f);
        public void Click() => Play(click, 0.5f, Random.Range(0.97f, 1.03f));
        /// <summary>葉をかじる「しゃくっ」（小さく、高く）。</summary>
        public void Nibble() => Play(steps != null && steps.Length > 0 ? steps[Random.Range(0, steps.Length)] : click, 0.16f, Random.Range(1.9f, 2.3f));
        public void Silk() => Play(silk, 0.55f);
        /// <summary>糸をたぐってのぼる、小さな「きゅっ」。</summary>
        public void SilkTick() => Play(click, 0.1f, Random.Range(2.3f, 2.7f));
        /// <summary>糸を切る「ぷつん」。</summary>
        public void SilkCut() => Play(silk, 0.32f, 1.9f);
        public void Land() => Play(land, 0.5f);
        /// <summary>ぴょん（跳ぶ音。ためて跳ぶほど、大きく低く）。</summary>
        public void Hop(float power)
        {
            if (_hop == null) _hop = MakeHop();
            Play(_hop, Mathf.Lerp(0.3f, 0.5f, power), Mathf.Lerp(1.12f, 0.88f, power) * Random.Range(0.97f, 1.04f));
        }

        AudioClip _hop;

        /// <summary>跳ぶ音の波形：低い所から高い所へ、すっと上がる、やわらかい音（0.2 秒）。</summary>
        static AudioClip MakeHop()
        {
            const int rate = 22050;
            int n = rate / 5;
            var d = new float[n];
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                ph += 2f * Mathf.PI * Mathf.Lerp(230f, 640f, u * u * (3f - 2f * u)) / rate;
                float env = Mathf.Clamp01(u / 0.04f) * Mathf.Pow(1f - u, 1.8f);
                d[i] = (Mathf.Sin(ph) + 0.25f * Mathf.Sin(2f * ph) + 0.08f * Mathf.Sin(3f * ph)) * env * 0.55f;
            }
            var c = AudioClip.Create("hop", n, 1, rate, false);
            c.SetData(d, 0);
            return c;
        }
        public void Complete()
        {
            Duck(6f);
            Play(complete, 0.9f);
        }
        public void Creature() => Play(creature, 0.85f);
        /// <summary>見つけたいきものが、あいさつしてくれた（小さく、高めに）。</summary>
        public void Greet() => Play(creature, 0.32f, Random.Range(1.3f, 1.45f));
        /// <summary>しぐさを観察した・なかよしが上がった。</summary>
        public void Friend() => Play(discover, 0.5f, 1.2f);
        /// <summary>しぐさを観察したときの、小さな「ぽん」（図鑑にスタンプ）。</summary>
        public void Stamp() => Play(discover, 0.22f, 1.6f);
        public void Travel() => Play(travel, 0.8f);
        public void Unlock() => Play(unlock, 0.8f);
        public void Caw(float volume) { Play(caw, volume, Random.Range(0.92f, 1.05f)); Hear("カラス「カー」", volume); }
        /// <summary>カモメの「ミャーオ」。</summary>
        public void Gull(float volume) { Play(AreaClip("gull"), volume, Random.Range(0.94f, 1.08f)); Hear("カモメ「ミャーオ」", volume); }
        public void Fall() => Play(fall, 0.55f, Random.Range(0.95f, 1.08f));
        public void Splash() => Play(splash, 0.85f);
        /// <summary>葉からたれたしずくが当たる、小さな「ぴちょん」。</summary>
        public void Drip() => Play(splash, 0.14f, Random.Range(2.2f, 2.6f));
        public void Rare()
        {
            Duck(3.2f);
            Play(rare, 0.95f);
        }
        /// <summary>落ちて着地した音（強く落ちたほど低く大きく）。</summary>
        public void Thud(float strength) => Play(land, Mathf.Lerp(0.45f, 1f, strength), Mathf.Lerp(1.05f, 0.75f, strength));

        /// <summary>
        /// 材質でちがう着地の音：かたい石は高く、木はふつう、地面は少し低く、やわらかい葉っぱはこもって小さく、
        /// キノコはぽよんと高く。
        /// </summary>
        public void Thud(float strength, string material)
        {
            float pitch = Mathf.Lerp(1.05f, 0.75f, strength), vol = Mathf.Lerp(0.45f, 1f, strength);
            switch (material)
            {
                case "stone": pitch *= 1.3f; vol *= 0.95f; break;
                case "wood": pitch *= 1.05f; break;
                case "leaf": pitch *= 0.8f; vol *= 0.7f; break;
                case "mushroom": pitch *= 1.45f; vol *= 0.9f; break;
                case "creature": pitch *= 0.9f; vol *= 0.75f; break;
                default: pitch *= 0.95f; break;
            }
            Play(land, vol, pitch);
        }

        /// <summary>水に落ちた音（勢いよく落ちるほど大きく、低い）。</summary>
        public void Splash(float strength) => Play(splash, Mathf.Lerp(0.55f, 1f, strength), Mathf.Lerp(1.12f, 0.85f, strength));
    }
}
