# Contact Tracing for RimWorld 1.7

> **AI-generated under human direction. Work in progress.** Tested in an automated in-game harness, not in long
> campaigns. Use a copy of your save. [How it was made and tested](#how-it-was-made-and-tested).

![Contact Tracing: find out who was exposed](docs/pictures/preview.jpg)

Flu and plague can spread indoors. A doctor can catch flu while tending a patient, then pass it to someone else over dinner. The outbreak letter helps you find the people who were exposed, even if they stayed well.

## Pictures

![Eight people selected in several rooms after pressing the button in the letter](docs/pictures/contacts-selected.jpg)

The button in the outbreak letter selects everyone who was recently exposed.

![The Health tab of a sick colonist with the source of the illness](docs/pictures/who-passed-it-on.jpg)

The Health tab shows who passed the illness on, how and on which day.

![A masked doctor and four patients in the ward](docs/pictures/ward.jpg)

Masks make close care safer for both sides.

![A long table full of people at dinner](docs/pictures/dinner.jpg)

One of them is already ill.

## Install

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). No DLC is required.
2. For a manual install, copy the built `ContactTracing` folder into RimWorld’s `Mods` folder. Check for `ContactTracing/About/About.xml` and `ContactTracing/Assemblies/ContactTracing.dll`.
3. Enable **Contact Tracing** after Harmony, Core and your expansions. Restart RimWorld. Try it on a copy of your save first.

Use only one set of disease rules. **Contagion** (`CheaterEater.Contagion`) is incompatible. Other mods that spread flu or plague could also give people two chances to catch the same illness.

## When someone gets sick

- **Open the outbreak letter.** Choose **Select recent contacts** to highlight people exposed on the outbreak map in the last two days. The letter stays in History while the outbreak lasts.
- **Check Health.** Hover over the illness to see who passed it on, how and on which day. The first patient and anyone who caught it outside these rules will have an unknown source.
- **Give patients a separate sickroom.** A medical bed stops the patient spreading illness through the room if no healthy person sleeps or rests in bed there. Close care still carries a risk. Keep the floor clean and let someone else cook.

Visitors, Hospitality guests, prisoners and slaves can catch and pass on illness. You can select exposed guests and prisoners without gaining control of their jobs or clothes. People who die, leave or are being carried are absent from the selection. Children follow the game’s disease and difficulty settings.

## Masks

Click the face mask in the map controls to turn on **Wear masks during an outbreak**. Each map remembers its own choice. The setting starts off. Free colonists assigned to Doctor work and those who are sick will favour masks in storage when choosing clothes. Allow masks in their outfits. They won’t leave bed or interrupt treatment to fetch one. You can also order someone to wear a mask yourself.

On maps with vacuum, they won’t trade better vacuum protection for a mask. They’ll skip a mask if the swap would break a clothing requirement they already meet. While drafted or with enemies on the map, they won’t swap an armor helmet for a cloth mask.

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
| Eating a sick cook’s meal | 6% | 3.75% |
| Sharing a room for an hour | 1% | 0.625% |

**Meals** can pass illness from cook to eater when both cooking and eating happen indoors. The cook’s mask counts when cooking and the eater’s when eating. If the cook leaves the map, the risk stops. It can return if they come back while still infectious with the same illness. Once they recover, even leftovers are safe from that illness.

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

Both numbers run from 0 to 1. An explicit rating replaces the helmet rule, even at zero. To add a whole-body disease, put [a Transmission entry](DESIGN.md#extending-the-rules) in its `HediffDef`. The [rules file](Defs/ContactTracing.xml) sets the contact chances and limits.

## Build and check

From this folder, use the .NET 10 SDK and set `RIMWORLD_DIR` to the RimWorld 1.7 install containing `Assembly-CSharp.dll` and `UnityStubs.dll`. Run `dotnet build Source/ContactTracing/ContactTracing.csproj -c Release`. The project copies the DLL to `Assemblies/`.

For the automatic check, use a disposable profile with Harmony, Core and Contact Tracing, no autostart save, and both `-quicktest -tracing-test`. The game creates a ward, saves, reloads and checks the results. Look for `[ContactTracing:test] PASS` or `[ContactTracing:test] FAIL` in the log. A missing result also means failure. The check deletes its own save on success and exits.

For new pictures, start the same kind of profile in a window of 1920 x 1080 with `-quicktest -tracing-tour`. The game builds a small hospital and stages nine scenes. After each `[ContactTracing:tour] ready N name` in the log, the screen holds still for 40 seconds. A script outside has to grab it and save it as `docs/pictures/<name>.jpg`. The log ends with `[ContactTracing:test] PASS plan=tour` or `FAIL`, and the game exits. [Captions](docs/pictures.md)

## How it was made and tested

AI coding agents wrote this mod: the design, the code, the tests, the pictures and these texts. One person directed them, set the goals and decided what to publish. That person did not write the code by hand, and the code has not had a line-by-line human review. AI reviewers read the changes.

The tests run the real game without a player. They check who catches what, masks, sickrooms, the outbreak letter, and saving and loading. They don’t replace long campaigns or other people’s mod lists, so please report what looks wrong. The larger mod by the same person was made the same way: [How Living World was made and tested](https://github.com/UrekD/LivingWorld/blob/main/docs/HOW-IT-WAS-MADE.md).

## Thanks

To CheaterEater for [Contagion](https://steamcommunity.com/sharedfiles/filedetails/?id=3739856426), which showed how good RimWorld is when illness spreads, and inspired this mod. The rules and code here are our own.

[Play checks](TEST-PLAN.md) · [Design and tuning](DESIGN.md) · [MIT license](LICENSE)
