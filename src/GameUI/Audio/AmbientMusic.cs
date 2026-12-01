using Microsoft.Xna.Framework.Audio;

namespace CraftingCreatureWorld.GameUI.Audio
{
    /// <summary>
    /// The game's background soundtrack: a procedurally rendered lo-fi loop
    /// played through a looping <see cref="SoundEffectInstance"/>. Rendering
    /// takes a few seconds, so it runs on a background thread and playback
    /// starts as soon as it finishes. Muting keeps the loop running at zero
    /// volume so it resumes in place.
    /// </summary>
    public sealed class AmbientMusic : IDisposable
    {
        private const int SampleRate = 44100;
        private const float PlayVolume = 0.55f;

        private readonly Task<short[]> _render;
        private SoundEffect? _effect;
        private SoundEffectInstance? _instance;
        private bool _started;

        public bool Muted { get; private set; }

        public AmbientMusic()
        {
            _render = Task.Run(() => LoFiSynth.RenderLoop(SampleRate));
        }

        /// <summary>Call once per frame; starts playback when the render is done.</summary>
        public void Update()
        {
            if (_started || !_render.IsCompleted)
                return;
            _started = true;

            var pcm = _render.Result;
            var bytes = new byte[pcm.Length * sizeof(short)];
            Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);

            _effect = new SoundEffect(bytes, SampleRate, AudioChannels.Stereo);
            _instance = _effect.CreateInstance();
            _instance.IsLooped = true;
            _instance.Volume = Muted ? 0f : PlayVolume;
            _instance.Play();
        }

        public void Toggle()
        {
            Muted = !Muted;
            if (_instance is not null)
                _instance.Volume = Muted ? 0f : PlayVolume;
        }

        public void Dispose()
        {
            _instance?.Stop();
            _instance?.Dispose();
            _effect?.Dispose();
        }
    }
}
