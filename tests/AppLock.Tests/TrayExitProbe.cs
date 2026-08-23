using System;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using AppLock.App.Views;

namespace AppLock.Tests;

/// <summary>
/// Shows the confirmation sheet with no owner window, which is the situation that crashed.
///
/// <para>
/// Asking to quit from the tray happens with the main window closed, so there is no window to own
/// the dialog. The old code called <c>MessageBox.Show(owner, ...)</c> with that null owner;
/// MessageBox builds a <c>WindowInteropHelper</c> from it, and that throws
/// "Value cannot be null. (Parameter 'window')". The exit confirmation is asked from the tray by
/// definition, so the one dialog guaranteed to hit it was the one on the way out.
/// </para>
///
/// <para>
/// What is measured here is the property that was missing: that the replacement can be shown and
/// answered with no owner at all. Clicking the actual tray menu item is deliberately not automated -
/// driving the notification-area flyout means automating the Windows shell, which is more fragile
/// than the thing it would be testing. That click stays a manual check, listed in
/// docs/04-plan-de-pruebas.md.
/// </para>
///
///   AppLock.Tests.exe --ui-tray-exit
/// </summary>
public static class TrayExitProbe
{
    public static int Run()
    {
        Console.WriteLine();
        Console.WriteLine("  The confirmation sheet with no owner window");
        Console.WriteLine("  -------------------------------------------");

        var outcome = 1;
        var thread = new Thread(() => outcome = Drive());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return outcome;
    }

    private static int Drive()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AppLock;component/Themes/Theme.xaml", UriKind.Absolute),
        });

        // First, prove the old route really does fail here. If MessageBox ever stops throwing on a
        // null owner, the rest of this test stops meaning anything and should be revisited rather
        // than quietly trusted.
        var oldWayThrew = false;
        try
        {
            MessageBox.Show(null, "x", "x", MessageBoxButton.YesNo);
        }
        catch (ArgumentNullException ex)
        {
            oldWayThrew = ex.ParamName == "window";
            Console.WriteLine($"    the old MessageBox route still fails the same way: {ex.Message}");
        }

        if (!oldWayThrew)
            Console.WriteLine("    NOTE: MessageBox no longer throws on a null owner; revisit this test.");

        var confirmed = false;
        var shown = false;

        var sheet = new ConfirmSheetWindow
        {
            // No Owner. That is the whole point.
            DataContext = new ConfirmSheetModel
            {
                Title = "Cerrar AppLock",
                Message = "Hay aplicaciones bloqueadas. ¿Desea cerrar de todos modos?",
                ConfirmText = "Sí, continuar",
            },
        };

        sheet.ContentRendered += (_, _) =>
        {
            shown = true;
            Console.WriteLine("    the sheet is on screen without an owner");

            var button = WaitForButton("Sí, continuar");
            if (button is null)
            {
                Console.WriteLine("    FAIL: its confirm button is not reachable");
                sheet.Close();
                app.Shutdown();
                return;
            }

            // Invoke and get out of the way. Sleeping here would block the very thread that has to
            // process the click - the first version of this test did exactly that and reported a
            // failure that was entirely its own.
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        };

        sheet.Closed += (_, _) =>
        {
            confirmed = sheet.Confirmed;
            Console.WriteLine($"    answering it returns: {(confirmed ? "sí" : "no")}");
            app.Shutdown();
        };

        try
        {
            sheet.Show();
            app.Run();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"    FAIL: showing it threw {ex.GetType().Name}: {ex.Message}");
            return 1;
        }

        var passed = shown && confirmed && oldWayThrew;
        Console.WriteLine(passed
            ? "  OK: the exit confirmation works with no window behind it"
            : "  FAIL: the ownerless confirmation is still broken");

        return passed ? 0 : 1;
    }

    private static AutomationElement? WaitForButton(string name)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var button = AutomationElement.RootElement.FindFirst(TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.NameProperty, name),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)));

            if (button is not null)
                return button;

            Thread.Sleep(150);
        }

        return null;
    }
}
