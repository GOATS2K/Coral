using Avalonia;using Avalonia.Controls;using Avalonia.Headless;using Avalonia.Headless.XUnit;using Avalonia.Input;using Avalonia.Threading;using Avalonia.VisualTree;using Coral.Desktop.ViewModels;using Coral.Desktop.Views;
namespace Coral.Desktop.Tests;
[Collection(nameof(Snapshots))]
public class TryNow{
 [AvaloniaFact] public async Task Drag(){
  var got=0;FileDrag.Override=_=>got++;
  var api=await RealServer.SignIn();var ui=await ViewShell.Create(api,name:"trynow");var w=ui.Window(1100,760);
  var album=(await api.Albums(100,0)).Data.First(a=>a.Name.StartsWith("Untrue"));ui.Shell.OpenAlbum(album.Id);
  Button? Row()=>w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b=>b.Classes.Contains("tr")&&b.DataContext is TrackRowViewModel{Title:"Archangel"});
  for(var i=0;i<300&&Row() is null;i++)await Tick();
  for(var i=0;i<20;i++)await Tick();
  var at=Row()!.TranslatePoint(new Point(200,20),w)!.Value;
  w.MouseDown(at,MouseButton.Left);w.MouseMove(at+new Point(40,0),RawInputModifiers.LeftMouseButton);w.MouseMove(new Point(1200,300),RawInputModifiers.LeftMouseButton);
  for(var i=0;i<30;i++)await Tick();
  w.MouseUp(new Point(1200,300),MouseButton.Left);
  File.WriteAllText("/tmp/trynow.txt",$"canShowFiles={ui.Shell.CanShowFiles} drags={got} toast={ui.Shell.Toast?.Line} playing={ui.Player.Current?.Track.Title} menu={string.Join(", ",ui.Shell.TrackMenu(((TrackRowViewModel)Row()!.DataContext!).Track).Select(m=>m.Text))}");
  FileDrag.Override=null;w.Close();
 }
 static async Task Tick(){Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();await Task.Delay(20);}
}
