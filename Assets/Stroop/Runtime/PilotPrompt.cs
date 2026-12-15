using System;
using System.IO;
using AvatarStroop.Core;

namespace AvatarStroop.Runtime
{
    // The observer sees only the current visible stimulus. No arbitrary text,
    // participant/trial identifier, task seed, target slot or response fields.
    public sealed class PilotPrompt
    {
        enum Kind : byte { Empty, Word, Arrow, Target, Array }
        readonly Kind kind;
        readonly byte value;
        readonly byte[] slots;

        PilotPrompt(Kind kind, byte value, byte[] slots = null)
        {
            this.kind = kind;
            this.value = value;
            this.slots = slots;
        }

        public bool IsWord => kind == Kind.Word;
        public bool IsArrow => kind == Kind.Arrow;
        public bool IsTarget => kind == Kind.Target;
        public bool IsArray => kind == Kind.Array;
        public Colour Word => (Colour)(value / 4);
        public Colour Ink => (Colour)(value % 4);
        public PilotDirection Arrow => (PilotDirection)value;
        public Colour TargetColour => (Colour)(value / 4);
        public VisualSearchPattern TargetPattern => (VisualSearchPattern)(value % 4);

        public bool TryItem(int slot, out Colour colour, out VisualSearchPattern pattern)
        {
            colour = default;
            pattern = default;
            if (slots == null || slot < 0 || slot >= slots.Length || slots[slot] == 0) return false;
            int code = slots[slot] - 1;
            colour = (Colour)(code / 4);
            pattern = (VisualSearchPattern)(code % 4);
            return true;
        }

        public static PilotPrompt Capture(PilotSession session, bool targetVisible, bool trialVisible)
        {
            if (session == null || session.Phase != PilotPhase.Formal ||
                session.Condition != PilotCondition.Live) return null;
            var trial = session.CurrentTrial;
            if (trial == null || trial.Outcome != "Pending") return null;
            if (session.TargetPreviewActive)
            {
                if (!targetVisible || !trial.IsVisualSearch) return null;
                var cue = trial.Stimulus.VisualSearch;
                return new PilotPrompt(Kind.Target, (byte)(4 * (int)cue.TargetColour + (int)cue.TargetPattern));
            }
            // Never send a planned, unpresented trial. The local renderer
            // and onset witness still decide what the participant can answer.
            if (!trialVisible || !trial.Onset.HasValue) return null;
            if (trial.Direction.HasValue) return new PilotPrompt(Kind.Arrow, (byte)trial.Direction.Value);
            var stimulus = trial.Stimulus;
            if (!stimulus.IsVisualSearch)
                return new PilotPrompt(Kind.Word, (byte)(4 * (int)stimulus.Word + (int)stimulus.Ink));
            var grid = stimulus.VisualSearch;
            var items = new byte[VisualSearchTrial.Columns * VisualSearchTrial.Rows];
            foreach (var item in grid.Items)
                items[item.Slot] = (byte)(1 + 4 * (int)item.Colour + (int)item.Pattern);
            return new PilotPrompt(Kind.Array, (byte)(4 * (int)grid.TargetColour + (int)grid.TargetPattern), items);
        }

        public bool Matches(PilotPeerFrame frame)
        {
            if (frame == null || !frame.SharePose || !frame.HeadValid || frame.OperatorReady ||
                frame.EchoSequence.HasValue || frame.NetworkHeld || frame.Condition != nameof(PilotCondition.Live) ||
                frame.Phase != nameof(PilotPhase.Formal)) return false;
            if (IsWord) return frame.Task == nameof(PilotTask.InkColour) || frame.Task == nameof(PilotTask.WordMeaning);
            if (IsArrow) return frame.Task == nameof(PilotTask.SameDirection) || frame.Task == nameof(PilotTask.OppositeDirection);
            return (IsArray || IsTarget) && frame.Task == nameof(PilotTask.VisualSearch);
        }

        public bool SameDisplay(PilotPrompt other)
        {
            if (other == null || kind != other.kind || value != other.value) return false;
            if (slots != null)
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i] != other.slots[i]) return false;
            return true;
        }

        internal static void Write(BinaryWriter writer, PilotPrompt prompt)
        {
            if (prompt == null) { writer.Write((byte)Kind.Empty); return; }
            writer.Write((byte)prompt.kind);
            writer.Write(prompt.value);
            if (prompt.slots != null) writer.Write(prompt.slots);
        }

        internal static PilotPrompt Read(BinaryReader reader)
        {
            Kind kind = (Kind)reader.ReadByte();
            if (kind == Kind.Empty) return null;
            byte value = reader.ReadByte();
            if (kind > Kind.Array || value >= 16 || (kind == Kind.Arrow && value >= 4))
                throw new InvalidDataException("Unknown stimulus.");
            if (kind != Kind.Array) return new PilotPrompt(kind, value);
            int count = 0, matches = 0;
            var grid = new byte[VisualSearchTrial.Rows * VisualSearchTrial.Columns];
            for (int i = 0; i < grid.Length; ++i)
            {
                byte item = grid[i] = reader.ReadByte();
                if (item == 0) continue;
                if (item > 16) throw new InvalidDataException("Invalid backpack.");
                count++;
                if (item == value + 1) matches++;
            }
            if ((count != 12 && count != 24) || matches != 1)
                throw new InvalidDataException("Invalid search array.");
            return new PilotPrompt(kind, value, grid);
        }
    }
}
