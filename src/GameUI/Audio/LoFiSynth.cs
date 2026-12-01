namespace CraftingCreatureWorld.GameUI.Audio
{
    /// <summary>
    /// Renders a seamless lo-fi ambient loop entirely in code: warm detuned
    /// electric-piano chords, a sparse pentatonic melody with tape-style echo,
    /// soft bass and vinyl crackle. The game ships no audio assets.
    /// </summary>
    internal static class LoFiSynth
    {
        private const double Bpm = 72.0;
        private const int Bars = 8;
        private const int BeatsPerBar = 4;

        // Fmaj9 -> Em7 -> Dm9 -> Cmaj9, two bars each.
        private static readonly int[][] Chords =
        {
            new[] { 53, 57, 60, 64, 67 },
            new[] { 52, 55, 59, 62 },
            new[] { 50, 53, 57, 60, 64 },
            new[] { 48, 52, 55, 59, 62 },
        };
        private static readonly int[] BassRoots = { 41, 40, 38, 36 };

        // (beat, midi, length in beats) - a sparse, hand-voiced phrase.
        private static readonly (double Beat, int Midi, double Len)[] Melody =
        {
            (1.0, 76, 1.5), (3.5, 72, 1.0), (5.0, 69, 2.0),
            (9.0, 74, 1.5), (11.5, 76, 1.0), (13.0, 79, 2.5),
            (17.0, 81, 1.5), (19.5, 76, 1.0), (21.0, 72, 2.0),
            (25.0, 74, 1.5), (27.5, 76, 1.0), (29.0, 72, 3.0),
        };

        // (harmonic number, amplitude, brightness decay; tau 0 = constant)
        private static readonly (int Num, float Amp, float Tau)[] EP =
            { (1, 1f, 0f), (2, 0.30f, 1.0f), (3, 0.12f, 0.5f), (4, 0.07f, 0.15f) };
        private static readonly (int Num, float Amp, float Tau)[] BassTimbre =
            { (1, 1f, 0f), (2, 0.12f, 0.8f) };
        private static readonly (int Num, float Amp, float Tau)[] Lead =
            { (1, 1f, 0f), (3, 0.15f, 0.35f), (5, 0.05f, 0.2f) };

        /// <summary>
        /// Renders the loop as interleaved 16-bit stereo PCM. Decay tails that
        /// cross the loop end are folded back into the start so it repeats
        /// without a seam.
        /// </summary>
        public static short[] RenderLoop(int sampleRate)
        {
            double beat = 60.0 / Bpm;
            int n = (int)Math.Round(Bars * BeatsPerBar * beat * sampleRate);
            int tail = 4 * sampleRate;
            int total = n + tail;

            var left = new float[total];
            var right = new float[total];
            var melL = new float[total];
            var melR = new float[total];

            for (int c = 0; c < Chords.Length; c++)
            {
                double startBeat = c * 8;
                var notes = Chords[c];
                for (int i = 0; i < notes.Length; i++)
                {
                    // slight strum so the chord blooms instead of hitting at once
                    double onset = startBeat * beat + i * 0.05;
                    float pan = (i / (float)(notes.Length - 1) - 0.5f) * 0.5f;
                    AddVoice(left, right, sampleRate, onset, 8 * beat, 1.1,
                        MidiFreq(notes[i]) * Detune(c * 7 + i), 0.16f, pan,
                        tau: 2.6, sustain: 0.20, attack: 0.012,
                        harmonics: EP, cutoff: 2400, wowPhase: (c * 5 + i) * 1.7);
                }

                for (int k = 0; k < 2; k++)
                {
                    AddVoice(left, right, sampleRate, (startBeat + k * 4) * beat, 3.5 * beat, 0.5,
                        MidiFreq(BassRoots[c]), 0.24f, 0f,
                        tau: 1.6, sustain: 0.35, attack: 0.03,
                        harmonics: BassTimbre, cutoff: 420, wowPhase: c * 2.3 + k);
                }
            }

            foreach (var (b, midi, len) in Melody)
            {
                AddVoice(melL, melR, sampleRate, b * beat, len * beat, 1.5,
                    MidiFreq(midi), 0.15f, 0.12f,
                    tau: 1.7, sustain: 0.30, attack: 0.025,
                    harmonics: Lead, cutoff: 3200, wowPhase: b * 0.9);
            }
            ApplyEcho(melL, melR, sampleRate, delaySeconds: 0.75 * beat, feedback: 0.35, cutoff: 2400);
            for (int i = 0; i < total; i++)
            {
                left[i] += melL[i];
                right[i] += melR[i];
            }

            AddVinyl(left, right, sampleRate, total);

            for (int i = n; i < total; i++)
            {
                left[i % n] += left[i];
                right[i % n] += right[i];
            }

            var pcm = new short[n * 2];
            for (int i = 0; i < n; i++)
            {
                pcm[2 * i] = ToSample(left[i]);
                pcm[2 * i + 1] = ToSample(right[i]);
            }
            return pcm;
        }

        private static void AddVoice(float[] left, float[] right, int sr,
            double onset, double dur, double release, double freq, float gain, float pan,
            double tau, double sustain, double attack, (int Num, float Amp, float Tau)[] harmonics,
            float cutoff, double wowPhase)
        {
            int start = (int)(onset * sr);
            int end = Math.Min(left.Length, (int)((onset + dur + release) * sr));

            double wowRate = 2 * Math.PI * 0.4;
            double tremRate = 2 * Math.PI * 0.25;
            double phase = 0;
            float lp = 0;
            float alpha = 1f - MathF.Exp(-2 * MathF.PI * cutoff / sr);
            float theta = (pan + 1f) * MathF.PI / 4f;
            float gL = gain * MathF.Cos(theta);
            float gR = gain * MathF.Sin(theta);

            for (int i = start; i < end; i++)
            {
                double t = (i - start) / (double)sr;

                double env = Math.Min(1.0, t / attack) * (sustain + (1 - sustain) * Math.Exp(-t / tau));
                if (t > dur)
                    env *= Math.Max(0.0, 1.0 - (t - dur) / release);

                // slow pitch wow + tremolo give the tape its drift
                double wow = 1.0 + 0.0012 * Math.Sin(wowRate * t + wowPhase);
                double trem = 1.0 + 0.07 * Math.Sin(tremRate * t + wowPhase * 1.3);
                phase += 2 * Math.PI * freq * wow / sr;

                double raw = 0;
                for (int h = 0; h < harmonics.Length; h++)
                {
                    var (num, amp, htau) = harmonics[h];
                    double a = htau <= 0 ? amp : amp * (0.2 + 0.8 * Math.Exp(-t / htau));
                    raw += a * Math.Sin(num * phase);
                }

                lp += alpha * ((float)(raw * env * trem) - lp);
                left[i] += lp * gL;
                right[i] += lp * gR;
            }
        }

        /// <summary>Feedback comb delay; in-place so each echo feeds the next.</summary>
        private static void ApplyEcho(float[] left, float[] right, int sr,
            double delaySeconds, double feedback, float cutoff)
        {
            int d = (int)(delaySeconds * sr);
            float a = 1f - MathF.Exp(-2 * MathF.PI * cutoff / sr);
            float lpL = 0, lpR = 0;
            for (int i = d; i < left.Length; i++)
            {
                lpL += a * (left[i - d] - lpL);
                lpR += a * (right[i - d] - lpR);
                left[i] += (float)feedback * lpL;
                right[i] += (float)feedback * lpR;
            }
        }

        private static void AddVinyl(float[] left, float[] right, int sr, int total)
        {
            var rng = new Random(1234);

            // band-limited hiss
            float lpL = 0, lpR = 0, hpL = 0, hpR = 0;
            float aLp = 1f - MathF.Exp(-2 * MathF.PI * 4000f / sr);
            float aHp = 1f - MathF.Exp(-2 * MathF.PI * 250f / sr);
            for (int i = 0; i < total; i++)
            {
                float nL = (float)(rng.NextDouble() * 2 - 1);
                float nR = (float)(rng.NextDouble() * 2 - 1);
                lpL += aLp * (nL - lpL); hpL += aHp * (lpL - hpL);
                lpR += aLp * (nR - lpR); hpR += aHp * (lpR - hpR);
                left[i] += (lpL - hpL) * 0.012f;
                right[i] += (lpR - hpR) * 0.012f;
            }

            // sparse dust pops
            int pops = (int)(total / (double)sr * 3);
            for (int p = 0; p < pops; p++)
            {
                int at = rng.Next(total);
                int len = (int)(sr * (0.0008 + rng.NextDouble() * 0.0017));
                float amp = 0.02f + (float)rng.NextDouble() * 0.04f;
                float theta = ((float)rng.NextDouble() * 2) * MathF.PI / 4f;
                float gL = amp * MathF.Cos(theta);
                float gR = amp * MathF.Sin(theta);
                float lp = 0;
                float alpha = 1f - MathF.Exp(-2 * MathF.PI * 3000f / sr);
                for (int i = at; i < Math.Min(total, at + len); i++)
                {
                    double t = (i - at) / (double)sr;
                    float x = (float)(Math.Exp(-t / 0.0006) * (rng.NextDouble() * 2 - 1));
                    lp += alpha * (x - lp);
                    left[i] += lp * gL;
                    right[i] += lp * gR;
                }
            }
        }

        private static short ToSample(float x)
        {
            float y = MathF.Tanh(x * 1.2f) * 0.85f;
            return (short)Math.Clamp((int)(y * 32767), -32768, 32767);
        }

        private static double MidiFreq(int midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

        private static double Detune(int seed)
        {
            int cents = seed * 37 % 9 - 4;
            return Math.Pow(2, cents / 1200.0);
        }
    }
}
