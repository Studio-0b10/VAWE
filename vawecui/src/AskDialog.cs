using Vintagestory.API.Client;

namespace Vawe.Cui
{
    /// <summary>A plain question from the server with a Yes and a No button. Closing it is a no.</summary>
    public class AskDialog : GuiDialog
    {
        readonly CuiAsk ask;
        bool answered;

        public AskDialog(ICoreClientAPI capi, CuiAsk ask) : base(capi) { this.ask = ask; }

        public override string ToggleKeyCombinationCode => null;
        public override double DrawOrder => 0.3;
        public override bool PrefersUngrabbedMouse => true;

        public override void OnGuiOpened()
        {
            const int w = 420, h = 100;
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var text = ElementBounds.Fixed(0, 30, w, h);
            var yes = ElementBounds.Fixed(0, 40 + h, 120, 26);
            var no = ElementBounds.Fixed(w - 120, 40 + h, 120, 26);
            bg.WithChildren(text, yes, no);
            SingleComposer = capi.Gui.CreateCompo("vawe-ask", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bg).AddDialogTitleBar("VAWE", () => TryClose())
                .BeginChildElements(bg)
                .AddStaticText(ask.Text, CairoFont.WhiteSmallText(), text)
                .AddSmallButton("Yes", () => Answer(true), yes).AsMain()
                .AddSmallButton("No", () => Answer(false), no)
                .EndChildElements().Compose();
            base.OnGuiOpened();
        }

        bool Answer(bool yes)
        {
            if (!answered) capi.SendChatMessage(yes ? ask.Yes : ask.No);
            answered = true;
            TryClose();
            return true;
        }

        public override void OnGuiClosed()
        {
            if (!answered) { answered = true; capi.SendChatMessage(ask.No); }
            base.OnGuiClosed();
        }
    }
}
