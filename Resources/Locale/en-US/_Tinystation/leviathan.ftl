ent-MobSpaceLeviathan = space leviathan
    .desc = When the space becomes too quiet, there is no hope, there is no escape, but there is this.

ent-MobSpaceLeviathanSegment = space leviathan segment
    .desc = A massive part of the leviathan's body.

leviathan-mind-rejected = The leviathan obeys no one.

## Announcements

leviathan-awakening-announcement = Something vast is waking beyond the lights of the station.
leviathan-warning-announcement = Long-range sensors are tracking a massive object circling closer to the station. Stop all needless noise, close the shutters on outer windows and stay out of open space.
leviathan-approaching-announcement = The object is coming for the station. Silence. Do not run, do not shoot, speak in whispers, keep away from windows and the hull. Small arms will not stop it.
leviathan-leaving-announcement = The object is moving away from the station.

## Debug commands

cmd-whale-no-player = This command needs your position: run it as a player.
cmd-whale-none = There is no leviathan.
cmd-whale-bad-number = "{ $value }" is not a number.

cmd-whalestatus-desc = Shows where the leviathan stands in the round and what it is doing.
cmd-whalestatus-help = Usage: whalestatus
cmd-whalestatus-stage = Stage { $stage }, call { $call } of 500, circle radius { $ring }, killed this round: { $killed }.
cmd-whalestatus-visit = Visit: { $patience } s of patience left, eaten { $meals } of { $mealsNeeded }, pain { $pain } of { $painLimit }.
cmd-whalestatus-body = { $entity }: position { $position }, speed { $speed }, lunging { $lunging }, damage { $damage }, in the stomach { $stomach }.
cmd-whalestatus-behavior = Decides for itself: { $auto }. Script { $behavior }, strike phase { $phase }.
cmd-whalestatus-attention = Attention: { $target } at { $position }, interest { $interest }, in sight { $visible }.
cmd-whalestatus-place = a place
cmd-whalestatus-calm = Nothing has its attention.
cmd-whalestatus-retaliation = Hurt by { $target }: will strike back.

cmd-whalewake-desc = Wakes the leviathan as a provocation would: it appears on its far circle and the call starts to grow.
cmd-whalewake-help = Usage: whalewake
cmd-whalewake-done = The leviathan is awake.
cmd-whalewake-failed = Could not wake it: it is already awake, was killed this round, or the map has no station.

cmd-whalecall-desc = Sets the call: 150 starts raids on things in space, 200 warns the station, 400 starts the visit.
cmd-whalecall-help = Usage: whalecall <number from 0 to 500>
cmd-whalecall-done = Call: { $call }.

cmd-whalevisit-desc = Sends the leviathan to the station, waking it first if it is asleep.
cmd-whalevisit-help = Usage: whalevisit [now]. With "now" there is no announcement and no wait.
cmd-whalevisit-done = The visit has been announced.
cmd-whalevisit-now = The visit has begun.
cmd-whalevisit-failed = A visit cannot start at stage { $stage }.
cmd-whalevisit-hint = no announcement and no wait

cmd-whaleleave-desc = Makes the leviathan end its visit and fly away.
cmd-whaleleave-help = Usage: whaleleave
cmd-whaleleave-done = The leviathan is leaving.
cmd-whaleleave-failed = Nothing to send away: the leviathan is asleep or already leaving.

cmd-whalereset-desc = Removes every leviathan and puts everything back to the start of a round: asleep, unhurt, not killed.
cmd-whalereset-help = Usage: whalereset
cmd-whalereset-done = Reset. Leviathans removed: { $count }.

cmd-whalespawn-desc = Spawns a leviathan outside of the round's story: it circles where it is put and reacts to what it notices.
cmd-whalespawn-help = Usage: whalespawn [x y]. Without coordinates it appears where you stand.
cmd-whalespawn-done = Leviathan spawned at { $position }.

cmd-whalestrike-desc = Orders a strike at a place: run-up, warning, dash.
cmd-whalestrike-help = Usage: whalestrike [x y]. Without coordinates it strikes where you stand.
cmd-whalestrike-done = Strike at { $position }.

cmd-whalenoise-desc = Makes a noise the leviathan hears from anywhere. Interest of 30 or more gets looked at, 70 or more gets struck.
cmd-whalenoise-help = Usage: whalenoise [x y] [interest]. Without coordinates it is where you stand, without interest it is 100.
cmd-whalenoise-done = Noise at { $position }, interest { $interest }.

cmd-whalekill-desc = Kills every leviathan through damage, so that the trophies drop.
cmd-whalekill-help = Usage: whalekill
cmd-whalekill-done = Leviathans killed: { $count }.

cmd-whalegoto-desc = Takes you to the leviathan.
cmd-whalegoto-help = Usage: whalegoto
cmd-whalegoto-done = You are at the leviathan.

cmd-whalebring-desc = Brings the leviathan, the whole body of it, to you.
cmd-whalebring-help = Usage: whalebring
cmd-whalebring-done = Leviathan moved to { $position }.

cmd-whalesteer-desc = Flies the leviathan by hand to judge its movement. Turns its scripts off until "auto".
cmd-whalesteer-help = Usage: whalesteer <go [x y] | orbit [radius] [x y] | lunge [x y] | speed <tiles/s> | freeze | auto>
cmd-whalesteer-go = Flying to { $position }.
cmd-whalesteer-orbit = Circling { $position } at { $radius } tiles.
cmd-whalesteer-lunge = Aimed lunge through { $position }.
cmd-whalesteer-speed = Speed: { $speed } tiles per second.
cmd-whalesteer-frozen = Frozen: { $state }.
cmd-whalesteer-auto = The leviathan decides for itself again.
cmd-whalesteer-manual = Manual control: behaviour scripts are off. To turn them back on: whalesteer auto.
