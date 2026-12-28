using DailyFinds;

NSApplication.Init();
var application = NSApplication.SharedApplication;
application.ActivationPolicy = NSApplicationActivationPolicy.Regular;
using var app = new AppDelegate();
application.Delegate = app;
application.Run();
