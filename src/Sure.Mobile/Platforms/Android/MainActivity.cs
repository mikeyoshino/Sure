using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Maui.Handlers;

namespace Sure.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeType = "text/plain")]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Android.Content.Res.ColorStateList transparentUnderline =
            Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);

        EntryHandler.Mapper.AppendToMapping("SureFlatInputs", (handler, view) =>
        {
            handler.PlatformView.BackgroundTintList = transparentUnderline;
        });
        PickerHandler.Mapper.AppendToMapping("SureFlatInputs", (handler, view) =>
        {
            handler.PlatformView.BackgroundTintList = transparentUnderline;
        });
        EditorHandler.Mapper.AppendToMapping("SureFlatInputs", (handler, view) =>
        {
            handler.PlatformView.BackgroundTintList = transparentUnderline;
        });
        base.OnCreate(savedInstanceState);
        ReceiveSharedDeal(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        ReceiveSharedDeal(intent);
    }

    private static void ReceiveSharedDeal(Intent? intent)
    {
        if (intent?.Action != Intent.ActionSend ||
            intent.Type != "text/plain" ||
            intent.GetStringExtra(Intent.ExtraText) is not string link ||
            Microsoft.Maui.Controls.Application.Current is not App app)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            app.ReceiveSharedDealLink(link);
        });
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus || Window == null)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Window.InsetsController?.SetSystemBarsAppearance(
                0, (int)WindowInsetsControllerAppearance.LightStatusBars);
        }
        else if (Window.DecorView != null)
        {
            Window.DecorView.SystemUiFlags = SystemUiFlags.Visible;
        }
    }
}
