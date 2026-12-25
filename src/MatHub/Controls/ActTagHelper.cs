using System.Net;
using System.Text;
using System.Text.Json;
using MatHub.Services.Devices;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace MatHub.Controls;

/// <summary>
/// The one code base of a button that does something on a device: <c>&lt;mh-act client="5" act="docker/stop" val-id="@c.Id" val-name="@c.Name" icon="pause" label="Stop" /&gt;</c>.
/// js/device.js sends it (<see cref="DeviceEndpoints"/>), asks first when <c>ask</c> is given, says how it went and shows the piece of the page again.
/// <c>url</c> instead of <c>act</c>: another address. <c>menu</c>: an item of a menu; <c>text</c>: the label stands beside the icon.
/// </summary>
[HtmlTargetElement("mh-act", TagStructure = TagStructure.WithoutEndTag)]
public sealed class ActTagHelper : TagHelper
{
    [HtmlAttributeName("client")] public long Client { get; set; }

    [HtmlAttributeName("act")] public string? Act { get; set; }

    [HtmlAttributeName("url")] public string? Url { get; set; }

    [HtmlAttributeName("icon")] public string Icon { get; set; } = "play";

    [HtmlAttributeName("label")] public string Label { get; set; } = string.Empty;

    [HtmlAttributeName("ask")] public string? Ask { get; set; }

    [HtmlAttributeName("danger")] public bool Danger { get; set; }

    [HtmlAttributeName("text")] public bool Text { get; set; }

    [HtmlAttributeName("menu")] public bool Menu { get; set; }

    [HtmlAttributeName("kind")] public string Kind { get; set; } = "secondary";

    /// <summary>page: the whole page is loaded again afterwards, a moment later.</summary>
    [HtmlAttributeName("after")] public string? After { get; set; }

    [HtmlAttributeName("values", DictionaryAttributePrefix = "val-")] public Dictionary<string, string?> Values { get; set; } = new(StringComparer.Ordinal);

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        if (Act is not null && !DeviceActions.All.ContainsKey(Act))
        {
            throw new InvalidOperationException($"There is no action \"{Act}\" (DeviceActions).");
        }

        var cls = Menu ? "mat-menu__item" + (Danger ? " mat-menu__item--danger" : string.Empty)
            : Text ? $"mat-btn mat-btn--{(Danger ? "danger" : Kind)} mat-btn--sm"
            : "mat-btn mat-btn--ghost mat-btn--icon mat-btn--sm" + (Danger ? " mh-danger" : string.Empty);
        var sb = new StringBuilder($"<button type=\"button\" class=\"{cls}\" data-post=\"{E(Url ?? $"/live/devices/{Client}/do/{Act}")}\" data-values=\"{E(JsonSerializer.Serialize(Values))}\"");
        if (Menu)
        {
            sb.Append(" role=\"menuitem\"");
        }
        else if (!Text)
        {
            sb.Append($" aria-label=\"{E(Label)}\" data-tip=\"{E(Label)}\"");
        }

        if (Ask is not null)
        {
            sb.Append($" data-ask=\"{E(Ask)}\" data-ask-ok=\"{E(Label)}\"");
        }

        if (Danger)
        {
            sb.Append(" data-danger");
        }

        if (After is not null)
        {
            sb.Append($" data-after=\"{E(After)}\"");
        }

        sb.Append('>').Append(Services.Ui.Icon(Icon));
        if (Menu || Text)
        {
            sb.Append($"<span>{E(Label)}</span>");
        }

        output.TagName = null;
        output.Content.SetHtmlContent(sb.Append("</button>").ToString());
    }
}
