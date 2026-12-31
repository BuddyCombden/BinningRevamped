# Binning Revamped

Binning Revamped is a somewhat ridiculously overengineered successor to drbirbdev's [Binning Skill](https://www.nexusmods.com/stardewvalley/mods/14073) mod. On one hand, it simply adds the binning skill, with immersive interactions and trash/items that make sense for where the trash can is. On the other hand, there are dozens of features; including a custom mastery flow, power ups, trash can upgrading, additional machines, and I manually customized the locations of trash cans on ~200 maps from vanilla and most of the expansion mods that you know. 
Further, I created an entire tool to allow me to define the locations, and trash/item outputs of each can. There are 4 rarities of items that can drop, event related item pools  that can fill cans after an event, and so much more.
I built this for fun, but also for my Sammi, who greatly enjoyed the Binning Skill mod, but came across some bugs and issues as it hasn't been updated since 2024.

## Dependencies

### Required
- Stardew Valley 1.6.9 or later
- [SMAPI](https://smapi.io) 4.1.0 or later
- [SpaceCore](https://www.nexusmods.com/stardewvalley/mods/1348) 1.26.0 or later
  - Houses the framework for custom skills

### Optional
- [Walk of Life - Rebirth](https://www.nexusmods.com/stardewvalley/mods/24355) 1.5.0-Beta5 or later
  - Full integration, alters XP gains and allows you to level up to 20 in the binning skill after completing a challenge at level 10. Levels 15 and 20 improve any binning professions you currently have.
- [Mastery Extended](https://www.nexusmods.com/stardewvalley/mods/23697) 2.3.1 or later
  - Full integration, alters XP gains and allows you to get all the professions using mastery stars.
- [Army of Jimothy](https://www.nexusmods.com/stardewvalley/mods/49457) 1.0.0 or later
  - Lets your Jimothys raid nearby towns to find extra trash overnight, and he places all his trash in a 'Trash Pile' that will give binning XP.
- [Generic Mod Config Menu](https://www.nexusmods.com/stardewvalley/mods/5098) 1.16 or later
  - Allows you to easily alter the configs of the mod to tweak the experience.
- Daisyneko's Earthy Recolor
  - Full recolor support for the relevant assets of the mod. Automatically applies if you have the recolor installed.

## Conflicts

drbirbdev's [Binning Skill](https://www.nexusmods.com/stardewvalley/mods/14073) is the only known conflict, which is fine as this is its successor.
There shouldn't be many mods out there that conflict with this one, I built and tested it on a 400 mod pack. Anything that alters trash cans or their drops will obviously have the potential for issues.
Any mods that do something with the dumpster on the railroad map could cause issues as well, Sword and Sorcery has a specific integration with binning revamped to handle the fact that they both use it as a teleport point.

## Build from source

With the game and SpaceCore installed, run this in the project folder:

```
dotnet build -c Release
```

If the game isn't in the default Steam folder, add `-p:GamePath="D:\path\to\Stardew Valley"`.

The build goes to `bin/Release`. To use it, copy `BinningRevamped.dll`, `manifest.json`, `assets` and `i18n` into `Mods/BinningRevamped`.


## AI Acknowledgement

I do wish to be transparent about my use of coding AI tools on this project as I know some feel very strongly about using mods made even partially with AI.
Much of the code for this mod was written using Claude Opus 5.5/5.6, under heavy supervision and functional micromanagement from myself (a tech professional by trade)
Absolutely **NONE** of the art assets were made using generative AI, I created all of them myself aside from ~15 sprites (reused from the base game and binning skill mod). There are quite literally more than hundreds of sprites in this mod and I am very proud of the pixel art work I managed without any training or reliance on gen AI (I am not a fan of AI art tools anyways).

***TLDR*** - Code was written with AI under supervision, NO ART was created using AI.

## Credits

Binning Revamped is based on the concept of [Binning Skill](https://www.nexusmods.com/stardewvalley/mods/14073) by **drbirbdev** ([source](https://github.com/drbirbdev/StardewValley)). These parts of the original live on in this mod:
- Binning Skill Icons (all 3 of them)
- Profession Icons
  - Recycler (and WoL gold version)
  - Sneak Icon (and WoL gold version, both were altered)
- the Advanced Recycling Machine
- the Fish Casserole food item
Thank you drbirbdev for your work on the original mod, it is still loads of fun even with the quirks it has gained as it ages.