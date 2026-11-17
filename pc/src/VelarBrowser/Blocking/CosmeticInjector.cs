using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Core;

namespace VelarBrowser.Blocking;

public sealed class CosmeticInjector
{
    private readonly RuleStore _rules;
    private readonly Dictionary<BrowserTab, string?> _domainScripts = new();
    private readonly HashSet<BrowserTab> _genericInjected = new();

    public CosmeticInjector(RuleStore rules) => _rules = rules;

    public void Attach(BrowserTab tab, CoreWebView2 core)
    {
        if (_genericInjected.Contains(tab)) return;
        _genericInjected.Add(tab);
        if (!string.IsNullOrWhiteSpace(_rules.GenericCss))
        {
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(BuildScript(_rules.GenericCss));
        }
    }

    public async Task ApplyForHostAsync(BrowserTab tab, CoreWebView2 core, string host)
    {
        if (_domainScripts.TryGetValue(tab, out var previous) && previous is not null)
        {
            try { core.RemoveScriptToExecuteOnDocumentCreated(previous); } catch { }
            _domainScripts[tab] = null;
        }
        var css = _rules.DomainCss(host);
        if (string.IsNullOrWhiteSpace(css)) return;
        try
        {
            var id = await core.AddScriptToExecuteOnDocumentCreatedAsync(BuildScript(css));
            _domainScripts[tab] = id;
        }
        catch
        {
            _domainScripts[tab] = null;
        }
    }

    public void Forget(BrowserTab tab) => _domainScripts.Remove(tab);

    private static string BuildScript(string css)
    {
        var json = JsonSerializer.Serialize(css);
        return """
(() => {
  const css = %CSS%;
  if (!css) return;
  const apply = () => {
    if (!document.head) return;
    const style = document.createElement('style');
    style.id = 'velar-shield-css';
    style.textContent = css;
    document.head.appendChild(style);
  };
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', apply, { once: true });
  } else {
    apply();
  }
})();
""".Replace("%CSS%", json);
    }
}
