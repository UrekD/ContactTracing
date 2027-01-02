# Contact Tracing for RimWorld 1.7

**[Subscribe on the Steam Workshop](https://go.urek.eu/ct)** or [download it from GitHub](#install)

> **AI-generated under human direction. Work in progress.** Tested in an automated in-game harness, not in long
> campaigns. Use a copy of your save. [How it was made and tested](#how-it-was-made-and-tested).

![Contact Tracing: find out who was exposed](https://raw.githubusercontent.com/UrekD/ContactTracing/main/About/Preview.png)

Flu and plague can spread indoors. A doctor can catch flu while tending a patient, then pass it to someone else over dinner. The outbreak letter helps you find the people who were exposed, even if they stayed well.

[![Trailer: a red line leads from Anton, the cook, to Luka, who ate the meal. The caption says 6% risk](https://img.youtube.com/vi/nNABM_z52Vo/maxresdefault.jpg)](https://youtu.be/nNABM_z52Vo)

Watch the trailer on YouTube: see who made whom sick.

**Want to see it first?** In the main menu: **Options → Mod options → Contact Tracing → Show me how it works**. [What you see there](#see-it-for-yourself)

## Pictures

![Eight people selected in several rooms after pressing the button in the letter](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/contacts-selected.jpg)

The button in the outbreak letter selects everyone who was recently exposed.

![Lines and rings on the map from two selected patients to the people they met](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/lines-two-sick.jpg)

Select a patient to see who met whom. Red lines lead to those who caught it from them, dashed yellow lines to those who were exposed.

![The Health tab of a sick colonist with the source of the illness](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/who-passed-it-on.jpg)

The Health tab shows who passed the illness on, how and on which day.

![A masked doctor and four patients in the ward](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/ward.jpg)

Masks make close care safer for both sides.

![A long table full of people at dinner](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/dinner.jpg)

One of them is already ill.

## Install

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). No DLC is required.
2. Get Contact Tracing in one of two ways:
   - **Steam:** [subscribe on the Workshop](https://go.urek.eu/ct). Steam downloads it and keeps it up to date.
   - **GitHub:** download the ZIP of the [latest release](https://github.com/UrekD/ContactTracing/releases/latest) and copy its `ContactTracing` folder into RimWorld’s `Mods` folder. Check for `ContactTracing/About/About.xml` and `ContactTracing/Assemblies/ContactTracing.dll`.
3. Enable **Contact Tracing** after Harmony, Core and your expansions. Restart RimWorld. Try it on a copy of your save first.

**Moving from the GitHub version to Steam?** Disable or delete the local copy, so that only one is active. RimWorld keeps mod settings per folder, so the Steam version can start with fresh ones: spread at 100% and outbreaks at **Random**, even if you had set 0%. Restart, then check both in Mod options before you load your colony. The mask switch of each map is in the save and stays as it was.

Use only one set of disease rules. **Contagion** (`CheaterEater.Contagion`) is incompatible. Other mods that spread flu or plague could also give people two chances to catch the same illness. [Which mods work with it?](https://github.com/UrekD/ContactTracing/blob/main/docs/COMPATIBILITY.md)

## See it for yourself

You don’t have to believe the numbers below. Open **Options → Mod options → Contact Tracing** in the main menu and press **Show me how it works**. No development mode and no command line.

The game opens a small house on a map of its own, with real colonists. For each scene you see what the guide promises, what the mod says and what happens. **Start** lets the people do it themselves until somebody falls ill. **200 times** runs the same scene 200 times through the same code your colony uses, with new dice each time, and shows how many caught it and what chance alone would give. A count outside that range turns red. Chance alone does that in at most 1% of counts, so one red count proves nothing. Please report it if the same scene keeps turning red.

**List of the single tries** shows what the counter counted, one line for each try: who met whom and how, the chance, and what came of it. You can copy the list and check it yourself. A count is dropped if the scene breaks, or if the spread setting or the predicted chance changes on the way.

| Scene | What it shows |
|---|---|
| A night in one bedroom | eight hours in the same room. As a control, a wall and a closed door between: the game keeps the rooms apart |
| Sharing a bed | one lies down beside the other, the highest chance in the table below |
| Talking | ten chats up close. As a control, eleven steps apart: the game allows no chat |
| Caring for a patient | nobody masked, the carer masked, both masked |
| A meal from an ill cook | cook without and with a mask |
| Recovered and protected | the carer had the flu 1, 10 or 20 days ago |
| Who had it from whom | what happened, beside what the Health tab says |
| Your own test | your choice of illness, distance, hours, door and masks, or move people by hand. One switch turns the mod’s rules off |

It never touches your colonies and never saves a game by itself. If you change how easily illness spreads there, your own setting comes back when you leave. RimWorld itself may still store its options and tutorial progress, as it does in any game. **Back to the main menu** ends it.

## When someone gets sick

**How flu and plague start** in Mod options decides who falls ill when the event strikes a home map:

| Choice | Who falls ill at the start |
|---|---|
| One person | RimWorld’s first pick |
| Random (default) | up to three people: a draw of one (70%), two (22%) or three (8%). With fewer than six colonists always one, with fewer than nine at most two. The second and third have a bed in the same room of up to 80 cells as the first, or talked with them in the last day. If nobody fits, it stays at one |
| As in the game | RimWorld’s usual draw: about 20–50% of your colonists and prisoners at once |

These are the people picked. RimWorld then checks immunity, so fewer can fall ill, or nobody. At 0% spread, and for caravans, RimWorld handles the event as usual.

- **Open the outbreak letter.** Choose **Select recent contacts** to highlight people exposed on the outbreak map in the last two days. The letter stays in History while the outbreak lasts.
- **Select a patient.** Lines lead to the people they met while infectious: solid red with an arrow to those who caught it from them, dashed yellow to those exposed in the last two days. Select an exposed person, colonist or guest, to see the line back to the patient. Everybody on a line has a ring in its color. At most 40 lines show at once, closest contacts first. An illness nobody can see yet draws no line. Turn off **Show who met whom on the map** in Mod options if you don’t want them.
- **Check Health.** Hover over the illness to see who passed it on, how and on which day. The first patient and anyone who caught it outside these rules will have an unknown source.
- **Give patients a separate sickroom.** A medical bed stops the patient spreading illness through the room if no healthy person sleeps or rests in bed there. Close care still carries a risk. Keep the floor clean and let someone else cook.

Visitors, Hospitality guests, prisoners and slaves can catch and pass on illness. People who die, leave or are being carried are absent from the selection. Children follow the game’s disease and difficulty settings.

## Visitors and captives

Select a colonist and right-click a guest, visitor, prisoner or slave. **Give a mask** sends the colonist to fetch one from a shelf or stockpile. A mask on the floor outside a stockpile is not used, and neither is one on an outfit stand, which holds a colonist’s own set. After **Select recent contacts**, the same button orders deliveries for the whole selection, including colonists. A mask must fit over everything already worn. People with protection already stay as they are. Visitors take the mask home as a gift. Your colonists won’t chase a departing party to get a used mask back.

For automatic deliveries, turn on **Wear masks during an outbreak**, then **Also for guests and prisoners** beside it. The second switch starts off on each map. Doctors and wardens bring masks while the outbreak lasts and supplies hold out. They use face masks first. Allow masks in any outfits you control.

**Sick visitors.** Set an ordinary bed to medical and use **Rescue** on a downed visitor. Once they’re your guest and in bed, a doctor can tend them if their care settings allow it. Hospitality guests can rest in their own beds. Hospitality disables the medical switch on a guest bed, so keep an ordinary medical bed free.

**Ask the group to leave.** During an outbreak, select one visitor from a visiting party. The question shows how many are visibly ill and how many others were recently exposed. They travel together and may infect one another on the road. Contact Tracing only simulates spread on the map. A trade caravan or a party on a quest has its own business.

- **Let them stay** leaves their plans alone. Neither game offers a way to make them wait for every patient to recover.
- For an ordinary visit, the group can leave early once it has arrived. RimWorld can send companions to carry a reachable downed visitor away.
- With **Hospitality**, the choice uses **Send away…**. Turning a group back on arrival is free. Ending a stay can cost goodwill according to how the visit went. The group may return later than usual. Hospitality normally waits for daylight and for downed or distressed members still in the group. A recovered guest may rejoin or form a new party.

Asking a party to leave could strand someone who cannot walk. This button waits if anyone in the group is unfit to travel or a downed visitor of the same faction is without a group. Visitors still make their own decisions.

## Masks

Click the face mask in the map controls to turn on **Wear masks during an outbreak**. Each map remembers its own choice. The setting starts off. Free colonists assigned to Doctor work and those who are sick will favour masks in storage when choosing clothes. Allow masks in their outfits. They won’t leave bed or interrupt treatment to fetch one. You can also order someone to wear a mask yourself.

When the last outbreak on this map ends or you turn the switch off, they try to return the masks they fetched by themselves to storage as soon as it’s safe. For a day after that nobody puts a returned mask on again without a reason. Then it is ordinary clothing. Masks you ordered them to wear stay on, and so do masks fetched with version 0.1.1. A helmet they took off for the mask lies in storage or on the floor meanwhile, and someone else can take it. Order them to wear what they should keep.

Keep one mask for each doctor and patient in a stockpile or on a shelf. A doctor may start work before fetching a mask, so check that both are wearing theirs before the first treatment.

On maps with vacuum, they won’t trade better vacuum protection for a mask. They’ll skip a mask if the swap would break a clothing requirement they already meet. While drafted or with enemies on the map, they won’t swap an armor helmet for a mask that is not armor. If that happens on the way to the mask, or the mask is no longer wanted, they leave it and keep the helmet.

| Clothing | Less chance of catching it | Less chance of passing it on |
|---|---:|---:|
| Face mask (Core) | 50% | 50% |
| Gas mask (Biotech) | 80% | 80% |
| Full armor helmet with toxic resistance, such as a vacsuit helmet | 80% | 80% |
| Surgical mask ([Vanilla Apparel Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1814987817)) | 60% | 70% |
| Scarf (Vanilla Apparel Expanded) | 20% | 20% |
| War mask (Core) | 0% | 0% |
| Visage mask (Ideology) | 0% | 0% |
| Ritual and ceremonial masks (Anomaly) | 0% | 0% |

Only the best covering on each person counts. A mask’s toxic resistance gives no extra protection. If two people wear face masks, the chance of passing on flu while tending falls from 8% to 2% before other reductions.

## How illness spreads

In Mod settings, **How easily illness spreads** runs from **0%** (no new exposure rolls or contacts) through **100%** (normal) to **200%** (double). Flu can spread for three days from onset, even before symptoms show. Plague can spread for two days from onset and only while visible. Full immunity ends spread sooner.

| Indoor contact at the normal setting | Flu | Plague |
|---|---:|---:|
| Talking | 2% | 1.25% |
| Tending, feeding a patient or carrying someone | 8% | 5% |
| Surgery | 12% | 7.5% |
| Sharing a bed | 16% | 10% |
| Eating food from a sick cook, per meal | 6% | 3.75% |
| Sharing a room for an hour | 1% | 0.625% |

**Meals** can pass illness from cook to eater when both cooking and eating happen indoors. The cook’s mask counts when cooking and the eater’s when eating. If the cook leaves the map, the risk stops. It can return if they come back while still infectious with the same illness. Once they recover, even leftovers are safe from that illness.

Eating 16 pieces of pemmican at one sitting carries the same risk as eating one simple meal from the same cook. If several cooks with the same illness made the pieces, only the highest chance counts. Flu and plague each get their own chance, in a simple meal as in pemmican.

**Rooms** must have a complete roof, closed doors and at most 80 cells. Once an hour, the game checks who shared the room at both ends of the hour. Everyone exposed is traced. Only one of them can catch each disease through that room that hour.

**Protection** improves with cleanliness and with the carer’s Medicine skill. Each level cuts the chance during tending by 2.5%, up to 50%. The game’s own immunity still applies. Penoxycyline blocks plague and leaves flu unchanged.

**Limits** apply to each disease separately. Each patient can infect up to two others. Each additional case on the map slows spread. After gaining full immunity, a person has 15 days of protection from contact.

| Colonists on the map | When contact stops making colonists sick |
|---|---|
| 1 or 2 | Always protected from contact |
| 3 to 8 | 2 sick colonists |
| 9 or more | One third sick, rounded down |

Carried colonists count too. The storyteller and other events can start above these limits. Their cases still count.

## How it differs from Contagion

[Contagion](https://steamcommunity.com/sharedfiles/filedetails/?id=3739856426) by CheaterEater came first and is the bigger mod. Contact Tracing is a small one built around one question: who gave it to whom?

| | Contagion | Contact Tracing |
|---|---|---|
| Flu and plague spread between people | yes | yes |
| Malaria, sleeping sickness, gut worms, muscle parasites | yes | no, as in the base game |
| Animals, corpses, insects, vomit and dirt | yes | no |
| Spread outdoors | yes | no |
| Time between infection and first symptoms | yes | no |
| Decides by itself when an outbreak starts | if you want | no, the storyteller does |
| The first letter says how the outbreak came in | yes | no |
| Select everyone who was exposed | no | yes |
| Lines on the map from a patient to the people they met | no | yes |
| Health tab names who passed it on, how and when | no | yes |
| Colonists put on masks by themselves in an outbreak | no | if you want |

Pick Contagion if disease should be a big part of your game, animals included. Pick this one if you want outbreaks you can trace and stop. Don’t run both.

## What stays the same

Contact Tracing adds no new illnesses, items, cures or incidents. It does not spread illness outdoors, between animals, in caravans or just because two people walked past each other. Malaria, sleeping sickness, wound infections, gut worms and muscle parasites are unchanged. The letter covers contacts since the outbreak began. It cannot reconstruct earlier visits.

If you remove the mod, the game keeps its illnesses and letters. The contact button disappears, but old letters may still tell you to click it. Saving again drops the tracking data. Keep a backup before changing your mod list.

## Add a mask with XML

Load the patch after Contact Tracing (`urekd.contacttracing`) and the clothing mod. Replace `MyMask` with the clothing’s `defName` in a file under `Patches/`. The example cuts the wearer’s risk by 40% and the risk to others by 60%.

```xml
<Patch>
  <Operation Class="PatchOperationAddModExtension">
    <xpath>Defs/ThingDef[defName="MyMask"]</xpath>
    <value>
      <li Class="ContactTracing.Mask">
        <wearer>0.4</wearer>
        <others>0.6</others>
      </li>
    </value>
  </Operation>
</Patch>
```

Both numbers run from 0 to 1. An explicit rating replaces the helmet rule, even at zero. To add a whole-body disease, put [a Transmission entry](https://github.com/UrekD/ContactTracing/blob/main/DESIGN.md#extending-the-rules) in its `HediffDef`. The [rules file](Defs/ContactTracing.xml) sets the contact chances and limits.

## Build and check

From this folder, use the .NET 10 SDK and set `RIMWORLD_DIR` to the RimWorld 1.7 install containing `Assembly-CSharp.dll` and `UnityStubs.dll`. Run `dotnet build Source/ContactTracing/ContactTracing.csproj -c Release`. The project copies two DLLs to `Assemblies/`: `ContactTracing.dll`, the mod, and `ContactTracingTests.dll`, the automatic checks below. The release ZIP holds only the mod, so the switches below do nothing there. `-p:Tests=false` builds only the mod.

For the automatic check, use a disposable profile with Harmony, Core and Contact Tracing, no autostart save, and both `-quicktest -tracing-test`. The game creates a ward, saves, reloads and checks the results. Look for `[ContactTracing:test] PASS` or `[ContactTracing:test] FAIL` in the log. A missing result also means failure. The check deletes its own save on success and exits.

With `-tracing-demo` in place of both, the game starts at the main menu instead and plays the whole demonstration: every scene ten times 200 times, the free room, a broken wall, a saved demonstration and a normal game after it.

For new pictures, start the same kind of profile in a window of 1920 x 1080 with `-quicktest -tracing-tour`. The game builds a small hospital and stages twenty scenes. Add `-tracing-tour-shots=<empty folder>` and the game writes each one there as `<name>.png`. Without it the screen holds still for 40 seconds after each `[ContactTracing:tour] ready N name` in the log, and a script outside has to grab it. `-tracing-tour-only=lines-dinner,ward` stages just those. The log ends with `[ContactTracing:test] PASS plan=tour` or `FAIL`, and the game exits. Without `-quicktest`, `-tracing-tour` holds four scenes of the demonstration in the same way. [Captions](https://github.com/UrekD/ContactTracing/blob/main/docs/pictures.md)

## How it was made and tested

AI coding agents wrote this mod: the design, the code, the tests, the pictures and these texts. One person directed them, set the goals and decided what to publish. That person did not write the code by hand, and the code has not had a line-by-line human review. AI reviewers read the changes.

The tests run the real game without a player. They check who catches what, masks, sickrooms, the outbreak letter, and saving and loading. They don’t replace long campaigns or other people’s mod lists, so please report what looks wrong. The larger mod by the same person was made the same way: [How Living World was made and tested](https://github.com/UrekD/LivingWorld/blob/main/docs/HOW-IT-WAS-MADE.md).

## Thanks

To CheaterEater for [Contagion](https://steamcommunity.com/sharedfiles/filedetails/?id=3739856426), which showed how good RimWorld is when illness spreads, and inspired this mod. The rules and code here are our own.

[Mods that work with it](https://github.com/UrekD/ContactTracing/blob/main/docs/COMPATIBILITY.md) · [Play checks](https://github.com/UrekD/ContactTracing/blob/main/TEST-PLAN.md) · [Design and tuning](https://github.com/UrekD/ContactTracing/blob/main/DESIGN.md) · [MIT license](LICENSE)
