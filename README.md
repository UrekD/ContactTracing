# Contact Tracing for RimWorld 1.7

A doctor catches flu from a patient, then eats with the rest of the colony. Who else was exposed? Contact Tracing lets flu and plague spread indoors and shows you whom to check.

**[Subscribe on Steam](https://go.urek.eu/ct)** · **[Install from GitHub](#install)** · [Watch the trailer](https://youtu.be/nNABM_z52Vo)

Needs Harmony, no DLC. Turn off Contagion first. **Use a copy of your save.** AI coding agents wrote this mod and one person directed them. It is tested mainly in automated games, not in long campaigns. [How it was made and tested](#how-it-was-made-and-tested)

![Lines and rings on the map from two selected patients to the people they met](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/lines-two-sick.jpg)

Anton and Ilse are selected. A **red arrow** points to someone who caught the illness. A **dashed yellow line** means exposed in the last two days, and perhaps still well.

**Outbreak right now?**

1. Open the outbreak letter and choose **Select recent contacts**. Closed it? Reopen it from **History** while the outbreak lasts.
2. Give the patients a medical room of their own, away from healthy sleepers. Let someone else cook.
3. Check that doctor and patient both wear a mask before the first treatment. Colonists fetch masks by themselves only if you [turn that on](#masks), on each map.
4. Hover over the illness in the **Health** tab to see who passed it on, how and on which day.

**[Try the demo](#see-it-for-yourself)** · **[No lines?](#no-lines-or-nobody-to-select)** · **[Masks](#masks)** · **[Guests and prisoners](#visitors-and-captives)** · **[Change the odds](#how-illness-spreads)** · **[Switch to Steam](#moving-from-github-to-steam)** · **[Remove](#removing-the-mod)** · **[Report a bug](#report-a-bug)** · **[Modding](#add-a-mask-with-xml)**

## Install

1. Install [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077).
2. Get Contact Tracing in one of two ways:
   - **Steam:** [subscribe on the Workshop](https://go.urek.eu/ct).
   - **GitHub:** download the ZIP of the [latest release](https://github.com/UrekD/ContactTracing/releases/latest) and copy its `ContactTracing` folder into RimWorld’s `Mods` folder. Check that `ContactTracing/About/About.xml` is there.
3. Enable **Contact Tracing** after Harmony, Core and your expansions, then restart RimWorld.

You can add it to a running save. Try a copy first.

Use only one set of disease rules. **Contagion** is incompatible, and any other mod that spreads flu or plague could give people two chances to catch the same illness. [Which mods work with it?](https://github.com/UrekD/ContactTracing/blob/main/docs/COMPATIBILITY.md)

With [Living World](https://go.urek.eu/lw), sick travellers can bring the plague to your door. Contact Tracing decides who catches it from them on your map.

### Moving from GitHub to Steam

Disable or delete the local copy, so that only one is active. Restart, then check **Options → Mod options → Contact Tracing** before you load your colony. RimWorld keeps mod settings per folder, so the Steam version can start with fresh ones. Spread is then back at 100% and outbreaks at **Random**, even if you had set 0%. The mask switch of each map is in the save and stays as it was.

### Removing the mod

Keep a backup, then disable the mod and load your save. Illnesses, clothes and letters stay. The contact button is gone, though old letters may still tell you to click it. The record of who met whom is lost when you save again.

## When someone gets sick

![Eight people selected in several rooms after pressing the button in the letter](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/contacts-selected.jpg)

**Select recent contacts** shows people exposed on this map in the last two days. It leaves out anyone who died, left the map or is being carried.

**Lines** appear when you select a patient. Select an exposed person, colonist or guest, to see the line back to the patient. At most 40 lines show at once. Infections come first, then the closest contacts, then the latest. An illness nobody can see yet draws no line.

**Rings** mark everybody on a line. A red ring means the person is visibly ill or stands on a red line, so it can sit at the end of a yellow line too. A ring alone doesn’t tell you who infected whom. Follow the arrow or read the Health tab.

![The Health tab of a sick colonist with the source of the illness](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/who-passed-it-on.jpg)

**A medical bed** keeps the patient from spreading illness through the room, as long as no healthy person sleeps or rests in bed there. Close care still carries a risk, and a clean floor lowers it. The mod never orders a quarantine. That is up to you.

Visitors, Hospitality guests, prisoners and slaves can catch and pass on illness too. Children follow the game’s disease and difficulty settings.

### No lines, or nobody to select?

- **“No one to select here yet”** means nobody on that map was exposed in the last two days, or those who were have died, left or are being carried.
- **No lines:** select one of the people involved. Check that **Show who met whom on the map** is on in Mod options. An illness that doesn’t show in Health yet draws no line.
- **You updated from 0.2.0 or earlier:** lines start with the contacts after the update. Earlier ones are still in the letter and the Health tab.
- **“Source unknown”** is normal for the first patient, and for anyone who fell ill through an event and not through contact.
- **Nobody infects anybody:** look at **How easily illness spreads** in Mod options. At 0% there are no new contacts.

## Masks

![A masked doctor and four patients in the ward](https://raw.githubusercontent.com/UrekD/ContactTracing/main/docs/pictures/ward.jpg)

Click the face mask in the map controls to turn on **Wear masks during an outbreak**. It starts off, and each map remembers its own choice. Colonists who do Doctor work and those who are sick then choose masks from storage when they change clothes.

- **Keep one mask for each doctor and patient** in a stockpile or on a shelf, and allow masks in their outfits.
- **Look before the first treatment.** A doctor may start work before fetching a mask. Nobody leaves bed or interrupts treatment for one. You can also order someone to wear a mask.
- **Afterwards they put the masks back.** They do so as soon as it’s safe, when the last outbreak on the map ends or you turn the switch off. Masks you ordered them to wear stay on.
- **Helmets:** one they took off for a mask lies in storage or on the floor meanwhile, and someone else can take it. Order them to wear what they should keep.
- **When they keep the helmet:** while drafted or with enemies on the map, they won’t swap an armor helmet for a mask that isn’t armor. In vacuum they won’t give up better protection against it. They also skip a mask if the swap breaks a clothing requirement.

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

Only the best covering on each person counts. A mask’s toxic resistance gives no extra protection. If two people wear face masks, the chance of passing on flu during treatment falls from 8% to 2%. Cleanliness and skill can lower it further.

## Visitors and captives

**Give a mask.** Select a colonist and right-click a guest, visitor, prisoner or slave. The colonist fetches a mask from a shelf or stockpile. Masks on an outfit stand or loose on the floor are not used. After **Select recent contacts**, the same button orders masks for everyone selected, colonists too. A mask must fit over what the person already wears. Visitors take theirs home.

**Automatic deliveries.** Turn on **Wear masks during an outbreak**, then **Also for guests and prisoners** beside it. Doctors and wardens bring masks while the outbreak lasts, face masks first. This second switch also starts off on each map.

**Sick visitors.** Set an ordinary bed to medical and use **Rescue** on a visitor who cannot walk. Once they are in bed as your guest, a doctor can tend them if their care settings allow it. Hospitality guests can rest in their own beds. Hospitality disables the medical switch on a guest bed, so keep an ordinary medical bed free.

**Ask the group to leave.** During an outbreak, select one visitor of a group. Before you decide, you see how many are visibly ill and how many others were recently exposed. The group leaves together. Contact Tracing stops checking for spread once they leave the map.

- **Let them stay** changes nothing. They still decide when to leave, even if someone is ill.
- The button waits while anyone in the group can’t travel, or while a downed visitor of their faction has no group. Otherwise someone could be left behind.
- It works for ordinary visits. Trade caravans and groups on a quest keep their own plans.
- With **Hospitality**, you confirm with **Send away…**. Turning a group back on arrival is free. Ending a stay can cost goodwill, depending on how the visit went, and the group may return later than usual. Hospitality normally waits for daylight and for members who are downed or distressed.

## How illness spreads

All settings are in **Options → Mod options → Contact Tracing**.

**How flu and plague start** decides who falls ill when the event strikes a home map:

| Choice | Who falls ill at the start |
|---|---|
| One person | RimWorld’s first pick |
| Random (default) | Up to three people: one (70%), two (22%) or three (8%). With fewer than six colonists always one, with fewer than nine at most two |
| As in the game | RimWorld’s usual draw: about 20–50% of your colonists and prisoners at once |

With **Random**, the second and third have a bed in the same small room as the first, or talked with them in the last day. If nobody fits, it stays at one. RimWorld then checks immunity, so fewer can fall ill, or nobody. At 0% spread, and for caravans, RimWorld handles the event as usual.

**How easily illness spreads** runs from **0%** (no spread through contact) through **100%** (normal) to **200%** (double). These are the chances at 100%:

| Indoor contact at the normal setting | Flu | Plague |
|---|---:|---:|
| Talking | 2% | 1.25% |
| Tending, feeding a patient or carrying someone | 8% | 5% |
| Surgery | 12% | 7.5% |
| Sharing a bed | 16% | 10% |
| Eating food from a sick cook, per meal | 6% | 3.75% |
| Sharing a room for an hour | 1% | 0.625% |

Flu can spread for three days from the start, even before symptoms show. Plague can spread for two days, and only while it is visible. Full immunity ends it sooner.

**Meals** carry illness when both cooking and eating happen indoors. The cook’s mask counts when cooking and the eater’s when eating. Leftovers are safe once the cook has recovered or left the map. They are risky again if the cook comes back still ill. Pemmican eaten at one sitting counts as one meal. If several cooks with the same illness made it, only the highest chance counts.

**Rooms** count if they have a complete roof, closed doors and at most 80 cells. Once an hour, the game checks who was there at both ends of the hour. All of them count as exposed. Only one of them can catch each disease through that room in that hour.

**What helps:** a clean room, and a carer who is good at Medicine. Each level cuts the chance during treatment by 2.5%, up to 50%. The game’s own immunity still applies. Penoxycyline blocks plague but not flu. After full immunity, a person is safe from catching the same illness through contact for 15 days.

**Limits** apply to each disease separately. Each patient can infect at most two others, and each further case on the map slows the spread.

| Colonists on the map | When contact stops making colonists sick |
|---|---|
| 1 or 2 | Always protected from contact |
| 3 to 8 | 2 sick colonists |
| 9 or more | One third sick, rounded down |

Carried colonists count too. The storyteller and other events can start above these limits. Their cases still count.

## See it for yourself

You don’t have to believe these numbers. In the main menu, open **Options → Mod options → Contact Tracing** and press **Show me how it works**. The game opens a small house with real colonists on a map of its own. It never touches your colonies.

[![Trailer: a red line leads from Anton, the cook, to Luka, who ate the meal. The caption says 6% risk](https://img.youtube.com/vi/nNABM_z52Vo/maxresdefault.jpg)](https://youtu.be/nNABM_z52Vo)

Pick a scene. You see the chance this guide gives, the chance the mod uses and what happens.

- **Start** lets the people do it themselves until somebody falls ill.
- **200 times** repeats the scene 200 times with the rules your colony uses. It shows how many caught it and the range you can expect from chance. A count outside that range turns red. That happens by chance in at most 1% of counts, so please report it only if the same scene keeps turning red. A count is dropped if the scene breaks or the chance changes on the way.
- **List of the single tries** shows who met, the chance of infection and the result of each attempt. You can copy the list.

| Scene | What it shows |
|---|---|
| A night in one bedroom | eight hours in the same room. As a control, a wall and a closed door between: the game keeps the rooms apart |
| Sharing a bed | two people share a bed, the riskiest [indoor contact](#how-illness-spreads) |
| Talking | ten chats up close. As a control, eleven steps apart: the game allows no chat |
| Caring for a patient | nobody masked, the carer masked, both masked |
| A meal from an ill cook | cook without and with a mask |
| Recovered and protected | the carer had the flu 1, 10 or 20 days ago |
| Who had it from whom | what happened, beside what the Health tab says |
| Your own test | your choice of illness, distance, hours, door and masks, or move people by hand. One switch turns the mod’s rules off |

If you change how easily illness spreads there, your own setting comes back when you leave. **Back to the main menu** ends the demo.

## What stays the same

Contact Tracing adds no new illnesses, items, cures or events. Illness doesn’t spread outdoors, between animals, in caravans or just because two people walked past each other. Malaria, sleeping sickness, wound infections, gut worms and muscle parasites work as before.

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

## Report a bug

[Open a report on GitHub](https://go.urek.eu/ct-bug), or write a comment on Steam. Please tell us:

- the version of Contact Tracing and your mod list
- your two settings, spread and outbreak start, and whether the mask switches are on
- what you expected and what happened, and what the letter or the Health tab said
- a save from just before it, if you have one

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

From this folder, use the .NET 10 SDK and set `RIMWORLD_DIR` to the RimWorld 1.7 install containing `Assembly-CSharp.dll` and `UnityStubs.dll`. Run `dotnet build Source/ContactTracing/ContactTracing.csproj -c Release`. It puts two DLLs into `Assemblies/`: `ContactTracing.dll` is the mod, `ContactTracingTests.dll` the automatic check. `-p:Tests=false` builds only the mod, as in the release ZIP.

For the check, use a throwaway profile with Harmony, Core and Contact Tracing and no autostart save. Start the game with `-quicktest -tracing-test`. It builds a ward, saves, reloads, checks the results and exits. Look for `[ContactTracing:test] PASS` in the log. `FAIL` or no result means it failed.

## How it was made and tested

AI coding agents wrote this mod: the design, the code, the tests, the pictures and these texts. One person directed them, set the goals and decided what to publish. That person did not write the code by hand, and nobody has reviewed it line by line. AI reviewers read the changes.

The tests run the real game without a player. They check who catches what, masks, sickrooms, the outbreak letter, and saving and loading. The demo test runs ten batches of 200 trials for each preset. It checks the custom room separately. None of this replaces long campaigns or your mod list, so please report what looks wrong. Our larger mod was made the same way: [How Living World was made and tested](https://go.urek.eu/lw-made).

## Thanks

To CheaterEater for [Contagion](https://steamcommunity.com/sharedfiles/filedetails/?id=3739856426), which showed how good RimWorld is when illness spreads, and inspired this mod. The rules and code here are our own.

[Mods that work with it](https://github.com/UrekD/ContactTracing/blob/main/docs/COMPATIBILITY.md) · [Design and tuning](https://github.com/UrekD/ContactTracing/blob/main/DESIGN.md) · [MIT license](LICENSE)
