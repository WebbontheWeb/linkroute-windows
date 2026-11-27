using Linkroute.Core;

namespace Linkroute;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // Read the modifier first: this process starts the moment a link is clicked,
        // and the key may be released while we're still loading.
        var picker = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
        var command = CommandLine.Parse(Environment.CommandLine);

        switch (command.Kind)
        {
            case CommandKind.Register:
                Registration.Register();
                return 0;
            case CommandKind.Unregister:
                Registration.Unregister();
                return 0;
        }

        var message = command is { Kind: CommandKind.Open, Argument: { } link } ? new LinkMessage([link], picker) : null;

        using var instance = new SingleInstance();
        if (!instance.IsPrimary)
        {
            // The tray app is already running: hand it the link and get out of the way.
            return message is null || SingleInstance.Forward(message) ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();
        using var app = new LinkrouteApp();
        instance.Listen(app.Receive);
        if (message is not null) app.Receive(message);
        Application.Run(app);
        return 0;
    }
}
