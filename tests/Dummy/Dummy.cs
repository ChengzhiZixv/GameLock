using System; using System.Reflection; using System.Windows.Forms;
[assembly: AssemblyProduct("GameLock Test Dummy")] [assembly: AssemblyTitle("Dummy")]
static class P { [STAThread] static void Main(string[] a) {
  // Harmless: shows a small window and exits by itself after two minutes.
  var f = new Form { Text = "GameLock Dummy", Width = 320, Height = 120, ShowInTaskbar = false };
  var t = new Timer { Interval = 120000 }; t.Tick += delegate { f.Close(); }; t.Start(); Application.Run(f); } }
