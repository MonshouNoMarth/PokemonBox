using Godot;

namespace PokemonBox;

/// <summary>Feel layer: short synthesized jingles (no audio files) and tween animations.</summary>
public partial class Effects : Node
{
    public enum Sfx { Select, Page, Deposit, Withdraw, Move, Release, Error }

    private const int Rate = 22050;
    private readonly Dictionary<Sfx, AudioStreamWav> _streams = new()
    {
        [Sfx.Select] = Tone((880, 0.05f)),
        [Sfx.Page] = Tone((660, 0.04f), (990, 0.05f)),
        [Sfx.Deposit] = Tone((523, 0.07f), (659, 0.07f), (784, 0.07f), (1047, 0.16f)),
        [Sfx.Withdraw] = Tone((1047, 0.07f), (784, 0.07f), (659, 0.07f), (523, 0.16f)),
        [Sfx.Move] = Tone((440, 0.05f), (660, 0.09f)),
        [Sfx.Release] = Tone((784, 0.09f), (587, 0.09f), (392, 0.2f)),
        [Sfx.Error] = Tone((196, 0.09f), (147, 0.16f)),
    };
    private readonly AudioStreamPlayer[] _players = new AudioStreamPlayer[4];
    private int _next;

    public bool Muted { get; set; }

    public override void _Ready()
    {
        for (int i = 0; i < _players.Length; i++)
            AddChild(_players[i] = new AudioStreamPlayer { VolumeDb = -10 });
    }

    public void Play(Sfx sfx)
    {
        if (Muted) return;
        var player = _players[_next = (_next + 1) % _players.Length];
        player.Stream = _streams[sfx];
        player.Play();
    }

    /// <summary>Builds a 16-bit mono clip: each note is a soft chiptune-like tone with a fast attack and an exponential tail.</summary>
    private static AudioStreamWav Tone(params (float Hz, float Seconds)[] notes)
    {
        var data = new byte[notes.Sum(n => (int)(n.Seconds * Rate)) * 2];
        var span = data.AsSpan();
        int offset = 0;
        foreach (var (hz, seconds) in notes)
        {
            int count = (int)(seconds * Rate);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)Rate, envelope = MathF.Min(1, i / 60f) * MathF.Exp(-4f * i / count);
                float wave = MathF.Sin(MathF.Tau * hz * t) + 0.3f * MathF.Sin(MathF.Tau * hz * 2 * t);
                BitConverter.TryWriteBytes(span[(offset + i * 2)..], (short)(wave * envelope * 9000));
            }
            offset += count * 2;
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Rate, Data = data };
    }

    // ---------------------------------------------------------------- animations

    public static void Pop(Control c)
    {
        c.PivotOffset = c.Size / 2;
        c.Scale = new(0.55f, 0.55f);
        c.CreateTween().TweenProperty(c, "scale", Vector2.One, 0.28).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    public static void FadeIn(CanvasItem c)
    {
        c.Modulate = c.Modulate with { A = 0 };
        c.CreateTween().TweenProperty(c, "modulate:a", 1f, 0.2);
    }

    /// <summary>Sends a sprite flying across the overlay layer (deposit and withdraw), then frees it.</summary>
    public static void Fly(Control layer, Texture2D sprite, Vector2 from, Vector2 to, double delay)
    {
        var rect = new TextureRect { Texture = sprite, Position = from, MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = Colors.Transparent };
        layer.AddChild(rect);
        var tween = rect.CreateTween();
        tween.TweenInterval(delay);
        tween.TweenProperty(rect, "modulate", Colors.White, 0.05);
        tween.TweenProperty(rect, "position", to, 0.38).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        tween.Parallel().TweenProperty(rect, "modulate:a", 0f, 0.12).SetDelay(0.3);
        tween.TweenCallback(Callable.From(rect.QueueFree));
    }
}
