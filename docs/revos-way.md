# Revo's Way: give your games the best cores

Some processors have two kinds of cores. Games run best on one kind, and everything else can use the other. This guide sets that up in RevoScope, the way Revo runs his own PC. It takes about five minutes, and you can undo all of it.

**Which part is for you?** Open the **CPU** page in RevoScope and look at the groups.

| You see | Examples | Go to |
|---|---|---|
| Two CCDs, one with 3D V-Cache | Ryzen 9 7900X3D, 7950X3D, 9900X3D, 9950X3D | [Ryzen with V-Cache](#ryzen-with-v-cache) |
| P-cores and E-cores | Most Intel Core processors since the 12th generation | [Intel with P-cores and E-cores](#intel-with-p-cores-and-e-cores) |
| Two CCDs, neither with V-Cache | Ryzen 9 5950X, 7950X, 9950X | [Ryzen with two equal CCDs](#ryzen-with-two-equal-ccds) |
| One group only | Ryzen 7 9800X3D, Ryzen 5 7600X | Nothing to do. All your cores are the same |

## Before you start

- **Measure first.** On the **Gaming** page, open **Test a Change** and capture a few runs in your game. Do it again afterwards. If it didn't help, undo it. Not every game gains from this.
- **Use one tool.** If you use Process Lasso, or limits you set in Task Manager, turn those off first.
- **Online games:** RevoScope hasn't been approved by any anti-cheat maker, so placing games is at your own risk. The wall in step 3 is the gentler way, because RevoScope never touches the game itself.

## Ryzen with V-Cache

Revo's PC: Ryzen 9 9950X3D, Radeon RX 7900 XTX.

**1. Choose who is in charge: AMD or RevoScope**

AMD has its own way. While you play, its driver works with Windows' Game Mode to put the second CCD to sleep. That's fine if it works for you, and then you don't need this guide. Revo's Way does the opposite: the second CCD stays awake and runs your background apps. The two get in each other's way, so pick one.

For Revo's Way, open **Tweaks** and turn **Game Mode** off. Leave AMD's chipset driver installed.

*Optional:* Revo also turned off the service `amd3dvcacheSvc` (**Services** page). Try it without this first.

**2. Move background apps to the other CCD**

1. Open **Processes** and click **Core Rules**.
2. Set **Background Apps Use CCD 1** to **Always**. If you use heavy apps such as video editors, choose **While I Play** so they get all cores the rest of the time.
3. Under **Never Touch**, keep `call of duty` and add any other game you don't want RevoScope to open. Click **Save**.

Windows' own programs and anti-cheats are never moved.

**3. Build a wall around Steam**

1. Close your games. On **Processes**, click **Core Walls**, then **New Wall** and pick **Steam**.
2. Choose the **V-Cache Cores (CCD 0)**.
3. Tick **Put a Shortcut on the Desktop** and **Open It Behind the Wall When Windows Starts**.

Every game that Steam starts now stays on the V-Cache cores. Do the same for other launchers you use. A game that a separate service opens, as the Xbox app does, can end up outside the wall.

**4. Games outside the wall (optional)**

In **Core Rules**, tick **Games Use the V-Cache Cores (CCD 0)**. RevoScope then opens each game for a moment when it starts, except those under Never Touch. Skip this if you only play from walled launchers.

**7900X3D and 9900X3D:** the V-Cache CCD has only six cores. A few games want more than that, so testing matters more here.

## Intel with P-cores and E-cores

Windows and Intel's Thread Director already sort most of this out, so expect a smaller gain. **Revo doesn't own one of these, so treat this part as a starting point** and test it.

1. Leave **Game Mode** on. The AMD step above isn't for you.
2. Open **Processes**, then **Core Rules**, and set **Background Apps Use E-cores** to **While I Play**. Click **Save**.
3. Play for a while and check the result. Stop here if it's good.
4. Only if a game still stutters: build a wall around Steam (**Core Walls**, **New Wall**) on the **P-cores**. Some games use the E-cores too and get slower with a wall. If yours does, remove it.

Never put a launcher on the E-cores. Its games would be stuck there too.

If Core Rules shows **Not held** next to an app, Windows is ignoring the wish. Pick the app, click **Change** and tick **Lock to These Cores**.

## Ryzen with two equal CCDs

Neither CCD is better for games, so the switches for games and background apps don't show up. What can help is keeping a game on one CCD, so its threads don't have to talk across the gap.

1. Build a wall around Steam on **CCD 0** (**Processes**, **Core Walls**, **New Wall**).
2. Move your heaviest background apps to **CCD 1**: pick one on **Processes**, click **Move to Cores** and tick **Remember for This App**.

Games that use more than eight cores can get slower. Test it.

## Check that it works

- **While you play:** the **CPU** page should show the game's CCD or P-cores busy and the others mostly quiet.
- **After you play:** open the report on the **Gaming** page. It shows how much of the game ran on the V-Cache cores or P-cores. Revo looks for nearly all of it.

## Undo it

- **Core Rules:** untick **Games Use**, set background apps to **Never**, and remove single apps from the list.
- **Core Walls:** pick the wall and click **Remove**. Its shortcut and startup entry go too, and the app's own startup entry comes back.
- **Game Mode:** turn it on again under **Tweaks**. If you turned off `amd3dvcacheSvc`, set it back to **Automatic** under **Services**.
- Restart the PC.

Questions, or results from your PC? Join the [RevoScope Discord](https://discord.gg/P2dc452cVe).
