namespace Sure.Mobile
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            MauiAppBuilder builder = MauiApp.CreateBuilder();
            Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping(
                "SurePressFeedback", (handler, view) =>
                {
                    if (view is Button button)
                    {
                        NativeMotion.Attach(button);
                    }
                });
            Microsoft.Maui.Handlers.ImageButtonHandler.Mapper.AppendToMapping(
                "SurePressFeedback", (handler, view) =>
                {
                    if (view is ImageButton button)
                    {
                        NativeMotion.Attach(button);
                    }
                });
            builder.UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("GoogleSansSureRegular.ttf", "GoogleSansSure");
                    fonts.AddFont("GoogleSansSureMedium.ttf", "GoogleSansSureMedium");
                    fonts.AddFont("GoogleSansSureSemibold.ttf", "GoogleSansSureSemibold");
                    fonts.AddFont("GoogleSansSureBold.ttf", "GoogleSansSureBold");
                });
            return builder.Build();
        }
    }
}
