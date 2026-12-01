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

TeaseBrain Sleepy()
{
    var brain=new TeaseBrain();
    for(int i=0;i<5;i++)brain.Handle("headpat",i*800);
    return brain;
}
var sleepy=new TeaseBrain();
var patActions=new List<string>();
for(int i=0;i<5;i++)patActions.Add(Need(sleepy.Handle("headpat",i*800),"gentle sleepy pat "+i).Action);
Check(patActions.SequenceEqual(new[]{"headpat","pat_loop","shy","headpat","yawn"}),"five gentle pats develop through shyness into a yawn");
Check(sleepy.Mood=="sleepy"&&sleepy.PendingFollowup!.Action=="doze","yawn schedules a brief doze");
long dozeAt=sleepy.PendingFollowup!.DueAt;
Check(sleepy.Tick(dozeAt-1)==null,"doze waits until touching has stopped");
var doze=Need(sleepy.Tick(dozeAt),"doze after yawn");
Check(doze.Action=="doze"&&sleepy.Mood=="dozing"&&doze.DurationMs==2400,"doze has a finite duration");
Check(doze.Followup==sleepy.PendingFollowup&&doze.Followup!.Action=="peek","short doze schedules its own natural wake");
Check(sleepy.Tick(dozeAt+1)==null,"doze is emitted only once");
Check(sleepy.Handle("hover_fast",dozeAt+2450)==null&&sleepy.Handle("hover_still",dozeAt+2451)==null,"passive cursor never wakes the pet before its continuation");
var awake=Need(sleepy.Tick(doze.Followup!.DueAt),"natural wake");
Check(awake.Action=="peek"&&sleepy.Mood=="affectionate"&&sleepy.PendingFollowup==null,"brief doze ends without another button");
Check(Need(sleepy.Handle("poke",doze.Followup.DueAt+100),"poke after natural wake").Action!="startle","already-awake pet does not keep being startled");

var waking=Sleepy();
long oldDozeAt=waking.PendingFollowup!.DueAt;
var wake=Need(waking.Handle("poke",3300),"poke during yawn");
Check(wake.Action=="startle"&&waking.Mood=="playful","explicit poke wakes a yawning pet");
Check(waking.Handle("poke",3310)==null,"duplicate poke does not replay the waking startle");
Check(waking.PendingFollowup!.Action=="peek","waking replaces the old doze continuation");
Check(waking.Tick(oldDozeAt)?.Action!="doze","old yawn cannot put the pet to sleep after waking");
Check(Need(waking.Handle("poke",6000),"next awake poke").Action!="startle","startle is reserved for sleepy states");

var asleep=Sleepy();asleep.Tick(asleep.PendingFollowup!.DueAt);
long sleepingWakeAt=asleep.PendingFollowup!.DueAt;
var gentleWake=Need(asleep.Handle("headpat",5500),"gentle pat while dozing");
Check(gentleWake.Action=="nuzzle"&&gentleWake.Movement=="nuzzle"&&asleep.Mood=="sleepy","a gentle pat lets the sleepy pet lean closer");
Check(asleep.Handle("headpat",5700)==null,"sleepy pat events still merge inside 250ms");
Check(asleep.Handle("headpat",6200)==null,"held sleepy pat does not restart its nuzzle");
Check(asleep.PendingFollowup!.Action=="doze"&&asleep.PendingFollowup.DueAt>sleepingWakeAt,"continued contact replaces waking with a quiet wait");
long newDozeAt=asleep.PendingFollowup!.DueAt;
Check(asleep.Tick(sleepingWakeAt)==null,"the previous natural wake cannot interrupt a new sleepy nuzzle");
Check(asleep.Tick(newDozeAt-1)==null&&Need(asleep.Tick(newDozeAt),"new doze after nuzzle").Action=="doze","sleep resumes only after the new quiet deadline");

var sparse=new TeaseBrain();
for(int i=0;i<8;i++)Check(Need(sparse.Handle("headpat",i*4600),"widely spaced pat").Action!="yawn","pats over 4500ms apart do not accumulate sleep");
var fastPats=new TeaseBrain();
for(int i=0;i<12;i++)Check(Need(fastPats.Handle("headpat",i*300),"fast pat").Action!="yawn","rapid 300ms contacts do not count as patient strokes");

var cancelSleep=Sleepy();long cancelledDozeAt=cancelSleep.PendingFollowup!.DueAt;cancelSleep.Reset(3400);
Check(cancelSleep.Mood=="calm"&&cancelSleep.PendingFollowup==null&&cancelSleep.Tick(cancelledDozeAt)==null,"focus or drag reset removes the complete sleepy sequence");
Check(Need(cancelSleep.Handle("poke",cancelledDozeAt+1),"poke after sleep reset").Action=="surprise","reset does not leave a stale wake-startle state");
var cancelDoze=Sleepy();cancelDoze.Tick(cancelDoze.PendingFollowup!.DueAt);long cancelledWakeAt=cancelDoze.PendingFollowup!.DueAt;cancelDoze.Reset(cancelledWakeAt-10);
Check(cancelDoze.Tick(cancelledWakeAt)==null&&cancelDoze.Mood=="calm","reset during sleep cancels natural wake too");

var originals=new TeaseBrain();
Check(Need(originals.Handle("poke",0),"original first phrase").Text=="干什么？","original first poke sample preserved");
Check(Need(originals.Handle("poke",1000),"original next phrase").Text=="怎么说？","original continued tease sample preserved");
originals.Reset();originals.Handle("poke",0);originals.Handle("poke",500);originals.Handle("poke",1000);
Check(Need(originals.Handle("headpat",1200),"original correction phrase").Text=="滚……不是，我不是这个意思","original correction stays whole");

Console.WriteLine($"PASS: {passed} checks; original interaction branches plus five-pat yawn, brief doze, natural wake, explicit waking, sleepy nuzzle, coalescing, reset and preserved speech samples.");
