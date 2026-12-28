using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// A preview the wizard asked for, once it stands in the world: the menu folds away so the mouse is yours to look around with,
    /// and keys move, turn, build or drop it. Moving asks the server for the same job at the new spot, with the same commands the wizard sends.
    /// </summary>
    public class HeldPreview
    {
        /// <summary>Where a wizard job goes, kept apart from the wizard's boxes so later changes there don't touch the preview that is up.</summary>
        public class Place
        {
            public string Head, Tail = "";     // the command before and after the spot
            public string X, Y, Z;             // as typed; X null = at the WorldEdit start mark
            public int Turn;                   // quarter turns
            public bool CanTurn, LowCorner;    // LowCorner: the spot is the low corner of the job's box, so the box can tell where a mark is
            public string Command() => $"{Head} {X} {Y} {Z}" + (Turn > 0 ? " " + Turn * 90 : "") + Tail;
        }

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        readonly Action<Place> moved;
        Place place, asked;                 // of the preview that is up, and of the one on its way
        int myJob, seenJob;
        bool fold, waiting;                 // fold the menu when the next preview shows; a preview is on its way
        double waitingSince;
        int dx, dy, dz, turns;              // key presses not sent yet
        long moveCallback;
        string then;                        // confirm or cancel, pressed while the preview was still moving

        /// <summary>Close the window that asked for the preview.</summary>
        public Action Fold;

        public HeldPreview(ICoreClientAPI capi, CuiSystem sys, Action<Place> moved)
        {
            this.capi = capi; this.sys = sys; this.moved = moved;
        }

        CuiJob Held() => sys.State?.Queue?.FirstOrDefault(j => j.Held && j.Mine);

        /// <summary>The preview on show came from the menu.</summary>
        public bool Up => waiting && moveCallback == 0 && place != null || Held() is CuiJob h && h.Id == myJob;
        public bool Moving => Up && (moveCallback != 0 || waiting);
        public bool CanMove => Up && place != null;
        public bool CanTurn => CanMove && place.CanTurn;

        /// <summary>The wizard is about to send commands that end in a preview. p = null: it can be built or dropped, not moved.</summary>
        public void Expect(Place p, bool foldMenu)
        {
            asked = p; fold = foldMenu; waiting = true; waitingSince = capi.World.ElapsedMilliseconds;
            if (foldMenu) { place = null; Forget(); }
            seenJob = Held()?.Id ?? 0;
            if (p?.X == null) return;
            // "~5" means from where you stand now; later key presses count from there
            var pos = capi.World.Player.Entity.Pos;
            p.X = Fixed(p.X, pos.X - Spawn().x); p.Y = Fixed(p.Y, pos.Y); p.Z = Fixed(p.Z, pos.Z - Spawn().z);
        }

        static string Fixed(string typed, double here)
        {
            if (!typed.StartsWith("~")) return typed;
            string rest = typed.Substring(1);
            int off = 0;
            return rest.Length == 0 || int.TryParse(rest, out off) ? ((int)Math.Floor(here) + off).ToString() : typed;
        }

        (int x, int z) Spawn()
        {
            var sp = capi.World.DefaultSpawnPosition;
            return sp != null ? ((int)sp.X, (int)sp.Z) : (capi.World.BlockAccessor.MapSizeX / 2, capi.World.BlockAccessor.MapSizeZ / 2);
        }

        void Forget()
        {
            dx = dy = dz = turns = 0; then = null;
            if (moveCallback != 0) { capi.Event.UnregisterCallback(moveCallback); moveCallback = 0; }
        }

        /// <summary>The server's state came in, or an answer to a command.</summary>
        public void Update()
        {
            if (waiting && (sys.LastReplyError && sys.LastReplyMs > waitingSince || capi.World.ElapsedMilliseconds - waitingSince > 120000))
            {
                waiting = fold = false; asked = null; Forget();
                Tell();
                return;
            }
            var held = Held();
            if (held == null || held.Id == seenJob) return;
            seenJob = held.Id;
            if (!waiting) return; // a preview from the chat: not ours to move
            waiting = false;
            myJob = held.Id;
            place = asked; asked = null;
            if (place != null && place.X == null)
            {
                if (place.LowCorner && held.Box != null) { place.X = (held.Box.X1 - Spawn().x).ToString(); place.Y = (held.Box.Y1 % 32768).ToString(); place.Z = (held.Box.Z1 - Spawn().z).ToString(); }
                else place = null;
            }
            if (place != null && !(int.TryParse(place.X, out _) && int.TryParse(place.Y, out _) && int.TryParse(place.Z, out _))) place = null;
            if (fold) { fold = false; if (sys.Cfg.FoldForPreview) capi.Event.EnqueueMainThreadTask(() => Fold?.Invoke(), "vawe-fold"); }
            if (then != null) { string t = then; Forget(); sys.Command(t); }
            else if (dx != 0 || dy != 0 || dz != 0 || turns != 0) SendSoon();
            Tell();
        }

        void Tell() => capi.Event.EnqueueMainThreadTask(sys.RaiseChanged, "vawe-preview");

        /// <summary>One block away from you, to your right, or up (negative: the other way).</summary>
        public bool Move(int ahead, int right, int up)
        {
            if (!CanMove) return false;
            var v = capi.World.Player.Entity.Pos.GetViewVector();
            int fx = Math.Abs(v.X) > Math.Abs(v.Z) ? Math.Sign(v.X) : 0, fz = fx != 0 ? 0 : v.Z > 0 ? 1 : -1;
            dx += fx * ahead - fz * right;
            dz += fz * ahead + fx * right;
            dy += up;
            SendSoon();
            return true;
        }

        public bool Turn()
        {
            if (!CanTurn) return false;
            turns++;
            SendSoon();
            return true;
        }

        /// <summary>Build it or drop it. While it is still moving, that waits until the preview is where it was sent.</summary>
        public bool End(string command)
        {
            if (!Moving) return false;
            then = command;
            return true;
        }

        // a moment after the last key press, so ten presses are one move
        void SendSoon()
        {
            if (moveCallback != 0) capi.Event.UnregisterCallback(moveCallback);
            moveCallback = capi.Event.RegisterCallback(_ => { moveCallback = 0; Send(); }, 300);
            sys.RaiseChanged();
        }

        void Send()
        {
            if (waiting) return; // Update sends the rest when the preview shows
            var held = Held();
            if (held == null || held.Id != myJob || place == null) { Forget(); sys.RaiseChanged(); return; }
            string end = then;
            int x = int.Parse(place.X) + dx, y = int.Parse(place.Y) + dy, z = int.Parse(place.Z) + dz;
            if (turns % 2 != 0 && held.Box != null) { int half = (int)(held.Box.Width - held.Box.Length) / 2; x += half; z -= half; } // turns about its middle
            var to = new Place { Head = place.Head, Tail = place.Tail, CanTurn = place.CanTurn, LowCorner = place.LowCorner, X = x.ToString(), Y = y.ToString(), Z = z.ToString(), Turn = (place.Turn + turns) % 4 };
            Forget();
            then = end;
            if (to.X == place.X && to.Y == place.Y && to.Z == place.Z && to.Turn == place.Turn)
            {
                if (then != null) { then = null; sys.Command(end); }
                sys.RaiseChanged();
                return;
            }
            Expect(to, false);
            moved(to);
            sys.CommandsInOrder(new List<string> { "cancel " + held.Id, "preview on", to.Command() });
            sys.RaiseChanged();
        }

        /// <summary>The lines on the screen panel: which keys do what.</summary>
        public IEnumerable<(string key, string text)> Lines()
        {
            var held = Held();
            if (held == null && !(waiting && place != null)) yield break;
            yield return ("held", held == null || Moving ? "Preview: moving it..." : $"Preview #{held.Id} {held.Label}: walk around it, it waits for you");
            yield return ("heldkeys", "  Ctrl+Shift+Enter builds it, Ctrl+Shift+Backspace drops it");
            if (CanMove) yield return ("heldmove", "  Ctrl+Shift+arrows move it, with Page Up and Page Down up and down" + (CanTurn ? ", R turns it" : ""));
            if (Up && !sys.Cfg.ClassicMode) yield return ("heldmenu", "  Ctrl+Shift+M opens the menu again");
        }
    }
}
