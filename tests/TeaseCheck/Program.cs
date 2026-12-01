using DeskMe;

int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;}
TeaseResponse Need(TeaseResponse? value,string name)=>value??throw new Exception(name+" unexpectedly suppressed");

var gentle=new TeaseBrain();
Check(Need(gentle.Handle("poke",0),"first poke").Action=="surprise","first poke surprises");
var move1=Need(gentle.Handle("poke",1000),"slow second");
var move2=Need(gentle.Handle("poke",2000),"slow third");
var move3=Need(gentle.Handle("poke",3000),"slow fourth");
Check(move1.Movement=="dodge"&&move2.Movement=="feint"&&move3.Movement=="counter","slow gestures rotate real movement");
Check(!gentle.IsPouting,"one-second spacing stays playful");
var slow=new TeaseBrain();slow.Handle("poke",0);slow.Tick(1600);
Check(Need(slow.Handle("poke",3000),"deliberate poke").Movement=="feint","deliberate pause changes movement");
var brisk=new TeaseBrain();brisk.Handle("poke",0);
Check(Need(brisk.Handle("poke",600),"brisk poke").Movement=="counter","brisk second touch reverses chase");

var rushed=new TeaseBrain();rushed.Handle("poke",0);rushed.Handle("poke",500);
var sulk=Need(rushed.Handle("poke",1000),"third fast poke");
Check(sulk.Action=="sulk"&&rushed.IsPouting,"three within 1700ms pout");
int restarts=0;for(int t=1100;t<=4000;t+=100)if(rushed.Handle("poke",t)!=null)restarts++;
Check(restarts==0,"rapid spam does not restart animation");
Check(rushed.Tick(5699)==null,"wait for actual silence");
var peek=Need(rushed.Tick(5700),"quiet peek");
Check(peek.Action=="peek"&&!rushed.IsPouting&&rushed.Mood=="softening","stop touching to soften naturally");
Check(rushed.Tick(5800)==null,"followup emits once");

var reconcile=new TeaseBrain();reconcile.Handle("poke",0);reconcile.Handle("poke",500);reconcile.Handle("poke",1000);
var soften=Need(reconcile.Handle("headpat",1200),"first calm pat");
Check(soften.Action=="soften"&&soften.Movement=="none"&&reconcile.Mood=="softening","first pat only softens");
var nuzzle=Need(reconcile.Handle("headpat",1600),"second calm pat");
Check(nuzzle.Action=="nuzzle"&&nuzzle.Movement=="nuzzle"&&reconcile.Mood=="affectionate","second pat nuzzles");
Check(reconcile.Tick(2700)==null,"new gesture cancels the old sulk continuation");
Check(reconcile.Tick(nuzzle.Followup!.DueAt-1)==null,"replacement continuation waits for its own deadline");
Check(reconcile.Tick(nuzzle.Followup.DueAt)!.Action=="peek"&&reconcile.Mood=="affectionate","replacement continuation preserves reconciled mood");

var pats=new TeaseBrain();
var firstPat=Need(pats.Handle("headpat",0),"first pat");
Check(firstPat.Action=="headpat","first pat begins clip");
Check(pats.Handle("headpat",100)==null&&pats.Handle("headpat",249)==null,"first 250ms contacts merge");
var continued=Need(pats.Handle("headpat",300),"continued pat");
Check(continued.Action=="pat_loop"&&continued.DurationMs<firstPat.DurationMs,"repeat pat continues short loop");
var patient=new TeaseBrain();patient.Handle("headpat",0);patient.Handle("headpat",800);
var shy=Need(patient.Handle("headpat",1600),"third gentle pat");
Check(shy.Action=="shy"&&patient.Mood=="shy","three gentle pats hide face");
Check(patient.Tick(shy.Followup!.DueAt)!.Action=="peek","shy continuation peeks back");

var reset=new TeaseBrain();reset.Handle("poke",0);reset.Handle("poke",500);reset.Handle("poke",1000);reset.Reset(1300);
Check(!reset.IsPouting&&reset.Mood=="calm"&&reset.Tick(10000)==null,"focus reset cancels old feelings and continuation");
Check(Need(reset.Handle("poke",10001),"new context").Action=="surprise","reset starts a new round");
reset.Tick(30001);
Check(reset.Mood=="calm"&&Need(reset.Handle("poke",30002),"idle reset").Action=="surprise","long inactivity resets naturally");
var natural=new TeaseBrain();var oldGreeting=Need(natural.Handle("poke",0),"natural reset first greeting");
natural.Tick(TeaseBrain.NaturalResetMs);
var newGreeting=Need(natural.Handle("poke",TeaseBrain.NaturalResetMs+1),"natural reset new greeting");
Check(newGreeting.Action=="surprise"&&newGreeting.Text!=oldGreeting.Text,"natural relaxation preserves phrase rotation in the next round");

var deterministicA=new TeaseBrain(4);var deterministicB=new TeaseBrain(4);
var history=new[]{("poke",0L),("poke",1000L),("poke",2000L),("headpat",3000L),("headpat",3800L),("headpat",4600L)};
foreach(var (g,t) in history)Check(deterministicA.Handle(g,t)==deterministicB.Handle(g,t),"deterministic sequence "+t);
var variants=new TeaseBrain();string? previous=null;var lines=new HashSet<string>();
for(int i=0;i<6;i++){var response=Need(variants.Handle("release",i*2000),"landing variation");Check(response.Text!=previous,"consecutive phrases differ");previous=response.Text;lines.Add(response.Text);}
Check(lines.Count==3,"phrases rotate through authored variants");

var cues=new TeaseBrain();cues.Handle("headpat",0);
Check(cues.Handle("hover_fast",100)==null,"passive movement cannot interrupt headpat");
Check(cues.Handle("hover_still",110)==null,"passive hover cannot interrupt headpat");
var overdue=cues.PendingFollowup;Check(overdue!=null,"has scheduled continuation");
cues.Reset(200);Check(cues.Tick(overdue!.DueAt)==null,"old followup cannot fire after reset");
var hover=Need(cues.Handle("hover_fast",3000),"fast hover");
Check(hover.Movement is "dodge" or "feint","fast hover moves");
Check(cues.Handle("hover_fast",3500)==null,"hover cooldown");
Check(cues.Handle("unknown",4000)==null,"unknown gesture ignored");
Check(Need(cues.Handle("poke",0),"clock rollback").Action=="surprise","clock rollback safely resets");

var boundary=new TeaseBrain();boundary.Handle("poke",0);boundary.Handle("poke",850);
Check(Need(boundary.Handle("poke",1701),"outside rapid window").Action!="sulk","three slower taps just outside the window stay playful");
var spam=new TeaseBrain();spam.Handle("poke",0);
for(int t=1;t<60;t++)Check(spam.Handle("poke",t)==null,"sub-60ms duplicate touch merged "+t);
Check(!spam.IsPouting,"duplicate events do not create an artificial sulk");

Console.WriteLine($"PASS: {passed} checks; timing branches, three real movements, rapid-input coalescing, softening/nuzzle, shy/pat-loop, quiet followup, focus reset, inactivity reset, deterministic variation, passive-cue priority.");
