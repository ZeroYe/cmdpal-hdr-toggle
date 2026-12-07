using System.Runtime.InteropServices;
using Microsoft.CommandPalette.Extensions;

namespace HdrToggleExtension;

[Guid("028de6a2-1391-41e0-8526-ea3383a2f4a4")]
public sealed partial class HdrToggleExtension : IExtension, IDisposable
{
    private readonly ManualResetEvent _extensionDisposedEvent;
    private readonly HdrToggleExtensionCommandsProvider _provider = new();

    public HdrToggleExtension(ManualResetEvent extensionDisposedEvent)
    {
        _extensionDisposedEvent = extensionDisposedEvent;
    }

    public object? GetProvider(ProviderType providerType)
    {
        return providerType switch
        {
            ProviderType.Commands => _provider,
            _ => null,
        };
    }

    public void Dispose()
    {
        _provider.Dispose();
        _extensionDisposedEvent.Set();
    }
}
