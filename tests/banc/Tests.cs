using System.Reflection; using Sandbox;
// Lance les tests écrits en script (classe CLASSE, UbTests par défaut). Un test « async Task » est suivi jusqu'au bout :
// Game.Scripting.Tick() reprend les await, comme le fait le moteur à chaque image.
static partial class Banc {
 static Type T(string n)=>Game.TypeLibrary.GetType(n)?.TargetType ?? throw new Exception("type de script absent : "+n);
 static object Call(object o,string n,params object[] a){ try{ return (o as Type??o.GetType()).GetMethod(n,All).Invoke(o is Type?null:o,a);}catch(TargetInvocationException e){ System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException); throw; } }
 static void Check(bool v,string m){ if(!v) throw new Exception(m); }
 static void Tick()=>typeof(ScriptSystem).GetMethod("Tick",All).Invoke(Game.Scripting,null);
 static void Suivre(Task t){ var fin=DateTime.UtcNow.AddSeconds(15); while(!t.IsCompleted){ Check(DateTime.UtcNow<fin,"le test ne se termine pas"); Thread.Sleep(5); Tick(); } t.GetAwaiter().GetResult(); }
 // Banque et inventaire ensemble : UbLinkTests.All a besoin d'une scène avec un UixService.
 static void Liaison(){ var scene=new Scene(); using var _=scene.Push(); var sv=new GameObject(scene).Components.Create(Game.TypeLibrary.GetType("UixService"),true); var jeu=Activator.CreateInstance(T("UbLinkFakeInventoryGame"));
  Call(sv,"StartHost",jeu); Call(T("UbLinkTests"),"All",sv,jeu); }
 public static int Test(string[] args){ int ok=0,bad=0; var src=Read(args); var classe=Environment.GetEnvironmentVariable("CLASSE")??"UbTests"; var filtre=Environment.GetEnvironmentVariable("FILTRE")??"";
  void Load(){ Fresh(); var r=Game.Scripting.LoadFiles(src); if(!r.Success){ Show(r); throw new Exception("chargement"); } }
  void One(string name,Action a){ try{ Load(); a(); ok++; Console.WriteLine("OK    "+name);}catch(Exception e){ bad++; Console.WriteLine("ECHEC "+name+" : "+(Environment.GetEnvironmentVariable("PILE")!=null?e.ToString():e.GetBaseException().Message)); } }
  Natif.Brancher();
  Load(); var names=T(classe).GetMethods(BindingFlags.Static|BindingFlags.Public).Select(m=>m.Name).Where(n=>n.Length>3&&char.IsDigit(n[1])&&char.IsDigit(n[2])&&n.StartsWith(filtre)).OrderBy(n=>n).ToArray();
  Check(names.Length>0||filtre=="L","aucun test trouvé");
  foreach(var n in names) One(n,()=>{ if(Call(T(classe),n) is Task t) Suivre(t); });
  if((filtre==""||filtre=="L")&&Game.TypeLibrary.GetType("UbLinkTests")!=null) One("L01_banque_et_inventaire",Liaison);
  Console.WriteLine($"{ok} réussis, {bad} en échec"); return bad==0?0:1; }}
