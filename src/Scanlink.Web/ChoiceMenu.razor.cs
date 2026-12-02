using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Scanlink.Web;

public partial class ChoiceMenu : ComponentBase
{
    private readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private bool open;
    private bool focusSelected;
    private ElementReference anchor;
    private ElementReference pop;
    private IJSObjectReference? module;
    private ChoiceBox? box;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Parameter]
    public string Value { get; set; } = "";

    [Parameter]
    public ProtocolChoice[] Choices { get; set; } = [];

    [Parameter]
    public EventCallback<string> Changed { get; set; }

    private string CurrentTone =>
        Choices.FirstOrDefault(choice => choice.Text == Value)?.Tone ?? "none";

    private string PopStyle
    {
        get
        {
            if (box is null)
                return "visibility:hidden";

            var height = Math.Min(Choices.Length, 8) * 36;
            var top = box.Bottom + 4;
            if (top + height > box.ViewHeight - 8)
                top = Math.Max(8, box.Top - 4 - height);
            return string.Create(invariant, $"top:{top:0}px;left:{box.Left:0}px;width:{box.Width:0}px");
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!focusSelected)
            return;

        focusSelected = false;
        try
        {
            await pop.FocusAsync();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async Task Toggle()
    {
        if (open)
        {
            open = false;
            return;
        }

        module ??= await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js?v=21");
        box = await module.InvokeAsync<ChoiceBox>("choiceBox", anchor);
        open = true;
        focusSelected = true;
    }

    private void Close() => open = false;

    private async Task Choose(string text)
    {
        open = false;
        await Changed.InvokeAsync(text);
    }

    private void OnKey(KeyboardEventArgs args)
    {
        if (args.Key == "Escape")
            open = false;
    }

    private sealed class ChoiceBox
    {
        public double Top { get; set; }

        public double Bottom { get; set; }

        public double Left { get; set; }

        public double Width { get; set; }

        public double ViewHeight { get; set; }
    }
}
