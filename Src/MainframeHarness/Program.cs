using MainframeHarness;

// MainframeHarness [--project <path>] [--screenshot <file.png> [--frames <n>] [--sequence <n>]] [--ui-scale <x>] [--size WxH] [--tab git|docs|flow] [--view main|git]
var options = HarnessOptions.Parse(args);
using var app = new HarnessApp(options);
app.Run();
return app.ExitCode;
