#nullable disable
using CefSharp;
using CefSharp.Wpf;
using System;
using System.IO;
using System.Windows;

namespace BrowserApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var settings = new CefSettings();

            // הגדרות שפה
            settings.Locale = "en-US";
            settings.AcceptLanguageList = "en-US,en";

            // שמירה על ביצועים וניקוי לוגים
            settings.LogSeverity = LogSeverity.Disable;

            // מנגנון זיכרון (Cache) - שומר התחברויות לגוגל/יוטיוב
            string cachePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvolvereBrowser\\Cache");
            settings.CachePath = cachePath;
            settings.PersistSessionCookies = true;

            // אתחול המנוע (בדיקה בטוחה למניעת קריסה)
            if (Cef.IsInitialized == false)
            {
                Cef.Initialize(settings);
            }
        }
    }
}