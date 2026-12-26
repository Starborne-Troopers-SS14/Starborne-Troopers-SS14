st14-sector-troopers-won = The troopers cleared the sector: the hive is destroyed.
st14-sector-hive-won = The hive held the sector: the troopers are wiped out.

st14-sector-template-command-description = Makes a blank 350x350 sector map with the sandstorm all around, the landing zone along the south-west edge and the hive along the north-east edge, and saves it into the server's data folder.
st14-sector-template-command-help = Usage: st14_sector_template [path] [tile]. Defaults to /st14_sector_template.yml and ST14FloorDunes.
st14-sector-template-command-no-tile = There is no tile { $tile }.
st14-sector-template-command-failed = Could not save { $path }.
st14-sector-template-command-done = Sector template saved: { $path }.

st14-sector-generate-command-description = Makes the ground of a 350x350 sector: cliffs with the mouths of caves, rocks, pits, resource points, grass, stones and tracks. Opens it on a new map for mapping.
st14-sector-generate-command-help = Usage: st14_sector_generate <map id> [style] [seed]. Styles: { $styles }. Without a seed the ground is new every time.
st14-sector-generate-command-hint-map = id of the new map, 500 for example
st14-sector-generate-command-hint-style = style of the ground
st14-sector-generate-command-hint-seed = seed: the same one makes the same map
st14-sector-generate-command-taken = Map { $map } exists already. Take another id or close it: rmmap { $map } (what is not saved is lost).
st14-sector-generate-command-no-style = There is no style { $style }. There are: { $styles }.
st14-sector-generate-command-no-seed = The seed has to be a whole number, not { $seed }.
st14-sector-generate-command-start = Making the ground, style { $style }, seed { $seed }...
st14-sector-generate-command-failed = The ground did not come out: { $error }
st14-sector-generate-command-done = Done, map { $map }. Cliffs and hills: { $bluffs }, ridges: { $ridges }, rocks: { $rocks }, pits: { $pits }, cave entrances: { $caves }, resource points: { $points }, decals: { $decals }.
st14-sector-generate-command-ways = From the edge to the nearest point { $near }-{ $far } tiles, opposite sides differ by { $uneven }%. Cover is never further than { $cover } tiles.
st14-sector-generate-command-next = Save: savemap { $map } /name.yml
    The same ground again: st14_sector_generate <map id> { $style } { $seed }
st14-sector-generate-command-caves = To see what lies behind the cave entrances: st14_sector_caves { $map } { $caves }

st14-sector-caves-command-description = Shows a mapper the caves behind the entrances of a map and the tunnels between them: digs them on a new map of their own. The map itself stays as it is, a round digs the caves by itself.
st14-sector-caves-command-help = Usage: st14_sector_caves <id of the map with the entrances> <id of the new map> [seed].
st14-sector-caves-command-hint-map = map the ST14CaveEntrance arches stand on
st14-sector-caves-command-hint-new = id of the new map for the caves
st14-sector-caves-command-hint-seed = seed: the same one makes the same caves
st14-sector-caves-command-no-map = There is no map { $map }.
st14-sector-caves-command-no-entrances = Map { $map } has no cave entrances. Put ST14CaveEntrance into the face of a mountain in the place of two straight pieces, ST14WallRockFaceFront.
st14-sector-caves-command-done = Caves on map { $map }: { $caves }, entrances: { $entrances }, tunnels: { $tunnels }. One or two of the tunnels are there when a battle begins, the others the bugs dig. Two entrances 17 to 46 tiles apart lead into the same cave.
st14-sector-caves-command-shut = There is no cave behind these entrances, it had no room: { $entrances }. In a round they lead nowhere. Move them away from the other entrances and from the northern edge.

st14-sector-gate-closed = The sector is shrouded in the storm, there is no way in.
st14-sector-gate-rear = The hive cannot pass into the deep rear: there is no way in from the front.
st14-sector-gate-solid = Solid ground on the other side, there is no way through.
st14-sector-gate-mountains = Mountains stand here, there is no way through.
st14-sector-side-federation = The Federation
st14-sector-side-arachnid = The hive
st14-sector-capture-start = Sector { $code }: { $side } holds every resource point and the enemy is driven out. If it stays so for { $minutes } min, the sector is theirs.
st14-sector-capture-stop = Sector { $code }: the capture is broken.
st14-sector-capture-paused = Both sides hold sectors of each other: the capture clocks are stopped.
st14-sector-captured = Sector { $code } is taken: { $side }.
st14-sector-announcer = Front HQ

## Subsectors: a sector belongs to whoever has a building on every one of its resource points
st14-nest-no-point = There is no resource point next to you.
st14-nest-already = A nest already grows on this point.
st14-nest-enemy = A human drill holds this point. Break it first.
st14-nest-start = A nest starts to grow over the resource point.
st14-nest-done = The nest has grown: this part of the sector belongs to the hive.

## The side for the war over a region
st14-side-title = Your side
st14-side-none = No side chosen.
    It cannot be changed until the region is taken.
st14-side-chosen = You fight for { $side } until the region is taken.
st14-side-chosen-region = You fight for { $side } until region { $region } is taken.
st14-side-federation = the Federation
st14-side-arachnids = the arachnids
st14-side-pick-federation = For the Federation
st14-side-pick-arachnids = For the arachnids

st14-side-confirm = Sure? { $side }

## Side choice screen

st14-side-choice-title = Choose your side
st14-side-choice-play = How you fight
st14-side-choice-note = The side holds until the region is taken whole. It cannot be changed before.
st14-side-lore-what-title = What
st14-side-lore-what = A war of extermination between the Terran Federation and the Arachnid Swarm, giant bugs ruled by the will of the brain bugs.
st14-side-lore-where-title = Where
st14-side-lore-where = Desert planets on the edge of known space. Each is split into regions, each region into sectors with resource points.
st14-side-lore-when-title = When
st14-side-lore-when = The far future, the height of the war. The fleet drops the Mobile Infantry wave after wave, the Swarm grows new hives faster than they burn.
st14-side-lore-why-title = Why
st14-side-lore-why = The Swarm wiped out the colonies of the Federation, the Federation came to wipe out the Swarm. There is no peace: a region goes to whoever holds all its sectors.
st14-side-federation-name = Federation
st14-side-federation-motto = Mobile Infantry. Ranks, fire, orders.
st14-side-federation-lore = The citizen soldiers of the Terran Federation. Dropped from orbit onto the planets of the Swarm to take sector after sector and hold them until reinforcements come.
st14-side-federation-play = Rifles, machine guns and grenades. Engineers raise walls and fortifications on resource points, medics drag the wounded out, the command sets the tasks on the map. Strength is in the ranks and the fire: stay together.
st14-side-arachnids-name = Swarm
st14-side-arachnids-motto = Arachnids. Claws, venom, numbers.
st14-side-arachnids-lore = Countless bugs ruled by one mind. The Swarm digs tunnels, grows queens and throws wave after wave at anyone who sets foot on its ground.
st14-side-arachnids-play = Claws, venom and acid. Queens lay larvae, the brain bug leads the hive, bugs evolve into new fighters. Strength is in the rush and the numbers: break the infantry lines and take the points.
