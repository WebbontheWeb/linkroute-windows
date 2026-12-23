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
        var command = CommandLine.Parse(NativeMethods.RawCommandLine());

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

        if (message is not null && NativeMethods.IsElevatedByUac())
        {
            // Clicked in an app running as administrator. Don't become the tray app: links from
            // ordinary apps couldn't reach it. An ordinary tray app wouldn't accept this link either.
            DirectOpen.Run(message);
            return 0;
        }

        using var instance = new SingleInstance();
        if (!instance.IsPrimary)
        {
            // The tray app is already running: hand it the link and get out of the way.
            if (message is not null && !SingleInstance.Forward(message)) DirectOpen.Run(message);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using var app = new LinkrouteApp();
        instance.Listen(app.Receive);
        if (message is not null) app.Receive(message);
        Application.Run(app);

        // Links that arrived while quitting: their senders have already exited.
        instance.StopListening();
        while (app.TryTakeUnrouted(out var late)) DirectOpen.Run(late with { Picker = false });
        return 0;
    }
}
