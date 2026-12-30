"""Builds src/RetroMania.Core/Publishers/publishers.json for Publisher Spotlight.

The list of publishers, their bios and their notable games is written here by hand. For each game the script reads
its English Wikipedia article once and keeps only facts: the year of release and the review scores in the article's
"Video game reviews" table. For each publisher it looks for a logo that is on Wikimedia Commons.

Run:  python -I build/make-publishers.py            (from the repository root; needs internet)
"""
import json, re, sys, time, urllib.parse, urllib.request

UA = "RetroManiaDataBuilder/1.0 (data build script)"
OUT = "src/RetroMania.Core/Publishers/publishers.json"

# id, name, other names the games databases use, Wikipedia article, founded, country, bio, games (Wikipedia titles;
# "Shown title|Wikipedia title" when they differ).
P = [
 ("bitmap-brothers", "The Bitmap Brothers", ["Bitmap Brothers", "Bitmap Bros"], "The Bitmap Brothers", 1987, "United Kingdom",
  "A London studio that treated games like records: striking metallic artwork, chart musicians on the soundtracks and its makers photographed like a band. On the Amiga and Atari ST its name on the box was reason enough to buy.",
  ["Xenon (video game)", "Speedball (video game)", "Xenon 2: Megablast", "Speedball 2: Brutal Deluxe", "Cadaver (video game)", "Gods (video game)", "Magic Pockets", "The Chaos Engine", "Z (video game)"]),
 ("codemasters", "Codemasters", ["Code Masters", "The Codemasters Software Company", "Codemasters Software"], "Codemasters", 1986, "United Kingdom",
  "Founded by the teenage Darling brothers, Codemasters sold budget games by the million with boasts printed on every box, then grew up into one of the great racing houses. Dizzy and Micro Machines both started here.",
  ["Dizzy – The Ultimate Cartoon Adventure", "Treasure Island Dizzy", "Fantasy World Dizzy", "BMX Simulator", "Micro Machines (video game)", "Micro Machines 2: Turbo Tournament", "Pete Sampras Tennis", "TOCA Touring Car Championship", "Colin McRae Rally (1998 video game)", "Cannon Fodder (video game)|Cannon Fodder (video game)"][:9]),
 ("sensible-software", "Sensible Software", ["Sensible"], "Sensible Software", 1986, "United Kingdom",
  "Jon Hare and Chris Yates made small men do great things. Their tiny sprites carried some of the most playable and funniest games of the 16-bit years, from football to war.",
  ["Parallax (video game)", "Wizball", "Microprose Soccer", "Mega Lo Mania", "Wizkid: The Story of Wizball II", "Sensible Soccer", "Cannon Fodder (video game)", "Cannon Fodder 2", "Sensible World of Soccer", "Sensible Golf"]),
 ("ocean", "Ocean Software", ["Ocean", "Ocean Software Ltd", "Ocean of America"], "Ocean Software", 1983, "United Kingdom",
  "The Manchester giant of the 8-bit and 16-bit years, famous for film and arcade licences and for loading screens with music you waited through gladly. Behind the licences sat one of Britain's best in-house teams.",
  ["Daley Thompson's Decathlon", "Head over Heels (video game)", "Wizball", "Batman (1989 video game)|Batman (1989 video game)", "RoboCop (1988 video game)", "The Untouchables (video game)", "Rainbow Islands: The Story of Bubble Bobble 2|Rainbow Islands", "The Addams Family (video game)", "Worms (1995 video game)"]),
 ("psygnosis", "Psygnosis", ["Psygnosis Limited", "Psygnosis Ltd", "Sony Psygnosis"], "Psygnosis", 1984, "United Kingdom",
  "Liverpool's Psygnosis wrapped its games in Roger Dean artwork and an owl logo, and made the Amiga look a generation ahead. It went on to define the first PlayStation with WipEout.",
  ["Barbarian (1987 video game)", "Obliterator", "Shadow of the Beast (1989 video game)", "Lemmings (video game)", "Agony (1992 video game)", "Shadow of the Beast II", "Microcosm (video game)", "Wipeout (video game)", "Destruction Derby", "Colony Wars", "G-Police"]),
 ("team17", "Team17", ["Team 17", "Team17 Software", "Team 17 Software"], "Team17", 1990, "United Kingdom",
  "Born from the Amiga public-domain scene in Yorkshire, Team17 turned out polished Amiga hits at a remarkable rate. Then a bedroom coder sent in a game about worms.",
  ["Full Contact (video game)", "Alien Breed", "Project-X", "Superfrog", "Body Blows", "Alien Breed II: The Horror Continues", "Arcade Pool", "Worms (1995 video game)", "Worms 2", "Worms Armageddon"]),
 ("bullfrog", "Bullfrog Productions", ["Bullfrog", "Bullfrog Productions Ltd"], "Bullfrog Productions", 1987, "United Kingdom",
  "Peter Molyneux's Guildford studio invented the god game and then kept inventing. Its games let you run a tribe, a theme park, a hospital and a dungeon, each with a wicked sense of humour.",
  ["Populous (video game)", "Powermonger", "Populous II: Trials of the Olympian Gods", "Syndicate (1993 video game)", "Magic Carpet (video game)", "Theme Park (video game)", "Dungeon Keeper", "Theme Hospital", "Populous: The Beginning"]),
 ("gremlin", "Gremlin Graphics", ["Gremlin", "Gremlin Interactive", "Gremlin Graphics Software"], "Gremlin Interactive", 1984, "United Kingdom",
  "Started above a Sheffield computer shop, Gremlin gave the 8-bit years Monty Mole and the 16-bit years Lotus and Zool. Many of Britain's best-known developers passed through its doors.",
  ["Wanted: Monty Mole", "Monty on the Run", "Thing on a Spring", "Bounder (video game)", "Lotus Esprit Turbo Challenge", "Lotus Turbo Challenge 2", "Zool", "Premier Manager", "Actua Soccer", "Loaded (video game)"]),
 ("ultimate", "Ultimate Play the Game", ["Ultimate", "Ashby Computers and Graphics", "Ultimate Play The Game"], "Ultimate Play the Game", 1982, "United Kingdom",
  "The secretive Stamper brothers released a run of ZX Spectrum games that each seemed impossible on the machine. Knight Lore's isometric rooms changed how British games looked for years.",
  ["Jetpac", "Pssst", "Cookie (video game)", "Lunar Jetman", "Atic Atac", "Sabre Wulf", "Underwurlde", "Knight Lore", "Alien 8", "Nightshade (1985 video game)", "Gunfright"]),
 ("rare", "Rare", ["Rare Ltd", "Rareware", "Rare Limited"], "Rare (company)", 1985, "United Kingdom",
  "What Ultimate became. From a farmhouse in Twycross, Rare mastered the NES, then gave Nintendo some of its biggest hits with rendered apes and a certain secret agent.",
  ["R.C. Pro-Am", "Battletoads (video game)", "Donkey Kong Country", "Killer Instinct (1994 video game)", "Donkey Kong Country 2: Diddy's Kong Quest", "GoldenEye 007 (1997 video game)", "Diddy Kong Racing", "Banjo-Kazooie (video game)", "Perfect Dark", "Conker's Bad Fur Day"]),
 ("us-gold", "U.S. Gold", ["US Gold", "U.S. Gold Ltd", "U. S. Gold"], "U.S. Gold", 1984, "United Kingdom",
  "Set up in Birmingham to bring American hits to British computers, U.S. Gold became Europe's biggest publisher of its day, with arcade conversions from Capcom and Sega filling the shelves every Christmas.",
  ["Beach Head (video game)", "Impossible Mission", "Gauntlet (1985 video game)", "Out Run", "Strider (1989 arcade game)", "Ghouls 'n Ghosts", "Forgotten Worlds", "Street Fighter II: The World Warrior", "Flashback (1992 video game)", "Another World (video game)"]),
 ("imagine", "Imagine Software", ["Imagine"], "Imagine Software", 1982, "United Kingdom",
  "Liverpool's Imagine rose and collapsed in eighteen months, on camera for the BBC. Ocean bought the name and used it for some of its finest arcade conversions.",
  ["Arcadia (video game)", "Alchemist (video game)", "Hyper Sports", "Green Beret (video game)|Rush'n Attack", "Yie Ar Kung-Fu", "Arkanoid", "Renegade (video game)", "Target: Renegade", "Salamander (video game)"]),
 ("elite", "Elite Systems", ["Elite", "Elite Systems Ltd"], "Elite Systems", 1984, "United Kingdom",
  "A Midlands publisher with a knack for arcade conversions on machines that had no business running them. Its Spectrum Ghosts 'n Goblins and Commando were playground legends.",
  ["Commando (video game)", "Ghosts 'n Goblins (video game)", "Paperboy (video game)", "Bomb Jack", "Space Harrier", "Ikari Warriors", "Buggy Boy", "Thundercats (video game)"]),
 ("hewson", "Hewson Consultants", ["Hewson", "Hewson Consultants Ltd"], "Hewson Consultants", 1981, "United Kingdom",
  "Andrew Hewson published the work of gifted lone programmers and let their names sell the games. Andrew Braybrook and Raffaele Cecco made the label a mark of technical brilliance.",
  ["Uridium", "Paradroid", "Quazatron", "Ranarama", "Exolon", "Cybernoid", "Nebulus (video game)", "Stormlord", "Zynaps"]),
 ("system-3", "System 3", ["System 3 Software", "System 3 Software Ltd"], "System 3 (company)", 1982, "United Kingdom",
  "Mark Cale's System 3 released few games and polished every one. International Karate and The Last Ninja showed how good a Commodore 64 could look and sound.",
  ["International Karate", "International Karate +", "The Last Ninja", "Last Ninja 2", "Last Ninja 3", "Myth: History in the Making", "Putty (video game)", "Constructor (video game)"]),
 ("cinemaware", "Cinemaware", ["Cinemaware Corporation"], "Cinemaware", 1985, "United States",
  "Cinemaware set out to make interactive films years before the idea was fashionable. Its Amiga games borrowed from matinee serials and looked like nothing else in 1986.",
  ["Defender of the Crown", "S.D.I. (video game)", "The King of Chicago", "Sinbad and the Throne of the Falcon", "Rocket Ranger", "Lords of the Rising Sun", "It Came from the Desert", "Wings (1990 video game)", "TV Sports: Football"]),
 ("lucasarts", "LucasArts", ["Lucasfilm Games", "LucasArts Entertainment", "LucasArts Entertainment Company", "Lucasfilm Games LLC"], "LucasArts", 1982, "United States",
  "George Lucas's games division wrote the funniest adventures ever made and never let you get stuck in a dead end. It also made flying an X-wing feel exactly as it should.",
  ["Maniac Mansion", "Zak McKracken and the Alien Mindbenders", "The Secret of Monkey Island", "Monkey Island 2: LeChuck's Revenge", "Indiana Jones and the Fate of Atlantis", "Day of the Tentacle", "Sam & Max Hit the Road", "Star Wars: X-Wing (video game)", "Star Wars: TIE Fighter", "Full Throttle (1995 video game)", "Grim Fandango"]),
 ("sierra", "Sierra On-Line", ["Sierra", "Sierra Entertainment", "Sierra On-Line, Inc.", "On-Line Systems"], "Sierra Entertainment", 1979, "United States",
  "Ken and Roberta Williams began with a mystery drawn on an Apple II and built the house of the graphic adventure. Sierra's Quest series taught a generation to save early and save often.",
  ["King's Quest I|King's Quest I", "Space Quest I|Space Quest I", "Leisure Suit Larry in the Land of the Lounge Lizards", "Police Quest: In Pursuit of the Death Angel", "King's Quest V", "King's Quest VI", "Quest for Glory: So You Want to Be a Hero", "Gabriel Knight: Sins of the Fathers", "Phantasmagoria (video game)", "Half-Life (video game)"]),
 ("electronic-arts", "Electronic Arts", ["EA", "Electronic Arts, Inc.", "EA Sports", "Electronic Arts Inc."], "Electronic Arts", 1982, "United States",
  "Trip Hawkins founded EA to treat programmers as artists, with album-style sleeves and their photographs on the back. Its sports games on the Mega Drive made it a giant.",
  ["M.U.L.E.", "Pinball Construction Set", "Archon: The Light and the Dark", "The Bard's Tale (1985 video game)", "Skate or Die!", "John Madden Football (1990 video game)", "Road Rash (1991 video game)", "Desert Strike: Return to the Gulf", "FIFA International Soccer", "NHL '94", "Need for Speed (video game)|The Need for Speed"]),
 ("activision", "Activision", ["Activision, Inc.", "Activision Inc.", "Mediagenic"], "Activision", 1979, "United States",
  "The first company to make games for someone else's console, founded by Atari programmers who wanted their names on their work. Its Atari 2600 cartridges were the best on the machine.",
  ["Kaboom! (video game)", "Pitfall!", "River Raid", "H.E.R.O. (video game)", "Pitfall II: Lost Caverns", "Ghostbusters (1984 video game)", "Little Computer People", "Hacker (video game)", "MechWarrior 2: 31st Century Combat", "Tony Hawk's Pro Skater (video game)|Tony Hawk's Pro Skater"]),
 ("microprose", "MicroProse", ["MicroProse Software", "Microprose", "MicroProse Software, Inc."], "MicroProse", 1982, "United States",
  "Founded by a fighter pilot and Sid Meier after a bet over an arcade game, MicroProse made simulations and strategy games with manuals as thick as novels. One more turn began here.",
  ["Silent Service (video game)", "Sid Meier's Pirates!", "Gunship (video game)", "F-19 Stealth Fighter", "Railroad Tycoon (video game)|Sid Meier's Railroad Tycoon", "Civilization (video game)", "Formula One Grand Prix (video game)", "UFO: Enemy Unknown|X-COM: UFO Defense", "Master of Orion", "Transport Tycoon", "Grand Prix 2"]),
 ("origin", "Origin Systems", ["Origin", "Origin Systems, Inc.", "ORIGIN Systems"], "Origin Systems", 1983, "United States",
  "Richard Garriott's Texan studio lived by its motto, We create worlds. Ultima gave role-playing games a conscience and Wing Commander gave them a film budget.",
  ["Ultima IV: Quest of the Avatar", "Ultima V: Warriors of Destiny", "Ultima VI: The False Prophet", "Wing Commander (video game)", "Wing Commander II: Vengeance of the Kilrathi", "Ultima VII: The Black Gate", "Ultima Underworld: The Stygian Abyss", "Strike Commander", "System Shock", "Crusader: No Remorse"]),
 ("id", "id Software", ["id", "id Software, Inc."], "Id Software", 1991, "United States",
  "A handful of friends in Texas who made the PC a games machine. Shareware episodes of Commander Keen, Wolfenstein and Doom spread from disk to disk and invented the first-person shooter.",
  ["Commander Keen in Invasion of the Vorticons", "Commander Keen in Goodbye, Galaxy", "Wolfenstein 3D", "Spear of Destiny (video game)", "Doom (1993 video game)", "Doom II", "Quake (video game)", "Quake II", "Quake III Arena"]),
 ("epyx", "Epyx", ["Epyx, Inc.", "Automated Simulations"], "Epyx", 1978, "United States",
  "Epyx owned the joystick-waggling summer. Its Games series turned the Commodore 64 into a living-room Olympics, and it designed the handheld that became the Atari Lynx.",
  ["Jumpman (video game)", "Pitstop II", "Impossible Mission", "Summer Games (video game)", "Summer Games II", "Winter Games", "World Games (video game)", "California Games"]),
 ("capcom", "Capcom", ["Capcom Co., Ltd.", "Capcom U.S.A.", "Capcom USA", "CAPCOM"], "Capcom", 1979, "Japan",
  "Osaka's Capcom built arcade games around big, bold characters and tough but fair action. Street Fighter II filled arcades again in 1991, and Mega Man and Resident Evil kept it at the top at home.",
  ["1942 (video game)", "Ghosts 'n Goblins (video game)", "Mega Man 2", "Strider (1989 arcade game)", "Final Fight (video game)", "Street Fighter II: The World Warrior", "Super Ghouls 'n Ghosts", "Mega Man X (video game)", "Resident Evil (1996 video game)", "Street Fighter Alpha 3"]),
 ("konami", "Konami", ["Konami Co., Ltd.", "Konami Industry", "Konami of America", "Ultra Games"], "Konami", 1969, "Japan",
  "Konami began with jukeboxes and became the most dependable name in the arcade and on the NES. Thirty lives by a famous code, a whip, a snake in a box: all Konami.",
  ["Frogger", "Track & Field (video game)", "Gradius (video game)", "Castlevania (1986 video game)", "Contra (video game)", "Metal Gear (video game)", "Teenage Mutant Ninja Turtles: Turtles in Time", "Super Castlevania IV", "International Superstar Soccer", "Castlevania: Symphony of the Night", "Metal Gear Solid (1998 video game)"]),
 ("sega", "Sega", ["SEGA", "Sega Enterprises", "Sega Enterprises, Ltd.", "Sega of America", "Sega AM2"], "Sega", 1960, "Japan",
  "Sega ruled the arcade with moving cabinets and blue skies, then took on Nintendo at home with a hedgehog and an attitude. Its consoles are gone but few libraries are loved more.",
  ["Zaxxon", "Hang-On", "Space Harrier", "Out Run", "After Burner", "Shinobi (1987 video game)", "Golden Axe (video game)", "Sonic the Hedgehog (1991 video game)", "Streets of Rage 2", "Virtua Fighter (video game)", "Sega Rally Championship", "Nights into Dreams"]),
 ("nintendo", "Nintendo", ["Nintendo Co., Ltd.", "Nintendo EAD", "Nintendo R&D1", "Nintendo of America"], "Nintendo", 1889, "Japan",
  "A playing-card maker from Kyoto that rebuilt the games industry after the crash of 1983. Its seal of quality meant something, and Mario, Zelda and Metroid still set the standard.",
  ["Donkey Kong (1981 video game)", "Super Mario Bros.", "The Legend of Zelda (video game)", "Metroid (video game)", "Super Mario Bros. 3", "Super Mario World", "The Legend of Zelda: A Link to the Past", "Super Metroid", "Super Mario 64", "The Legend of Zelda: Ocarina of Time"]),
 ("namco", "Namco", ["Namco Limited", "Namco Ltd.", "Namcot", "Namco Bandai"], "Namco", 1955, "Japan",
  "Namco made the golden age of the arcade golden. Pac-Man was the first game character the whole world knew, and Galaga and Pole Position still draw a crowd.",
  ["Galaxian", "Pac-Man", "Galaga", "Dig Dug", "Pole Position", "Xevious", "Rolling Thunder (video game)", "Splatterhouse", "Ridge Racer (1993 video game)", "Tekken (video game)", "Tekken 3"]),
 ("taito", "Taito", ["Taito Corporation", "Taito America", "Taito Corp."], "Taito", 1953, "Japan",
  "Taito's Space Invaders caused a coin shortage and started everything. A decade later two bubble-blowing dinosaurs proved it had lost none of its touch.",
  ["Space Invaders", "Qix", "Elevator Action", "Arkanoid", "Bubble Bobble", "Rainbow Islands: The Story of Bubble Bobble 2", "Operation Wolf", "Chase H.Q.", "The NewZealand Story", "Darius (video game)", "Puzzle Bobble"]),
 ("snk", "SNK", ["SNK Corporation", "SNK Playmore", "Shin Nihon Kikaku"], "SNK", 1978, "Japan",
  "SNK put the arcade in the home with the Neo Geo, at a price to match. Its fighting games and the gloriously animated Metal Slug kept the machine alive for fourteen years.",
  ["Ikari Warriors", "Fatal Fury: King of Fighters", "Art of Fighting", "Samurai Shodown (1993 video game)", "The King of Fighters '94", "Metal Slug (1996 video game)", "The King of Fighters '98", "Metal Slug X|Metal Slug 2", "The Last Blade", "Garou: Mark of the Wolves"]),
 ("square", "Square", ["Squaresoft", "Square Co., Ltd.", "Square Soft", "SquareSoft", "Square Enix"], "Square (video game company)", 1986, "Japan",
  "Square named its last-chance game Final Fantasy and never needed another last chance. On the Super Nintendo and PlayStation it made role-playing games the grandest shows in gaming.",
  ["Final Fantasy (video game)", "Final Fantasy IV", "Secret of Mana", "Final Fantasy VI", "Chrono Trigger", "Super Mario RPG", "Final Fantasy VII", "Final Fantasy Tactics", "Xenogears", "Final Fantasy IX"]),
 ("atari", "Atari", ["Atari, Inc.", "Atari Games", "Atari Corporation", "Atari Inc.", "Atari Corp."], "Atari, Inc.", 1972, "United States",
  "Where it began. Atari put Pong in a bar, the 2600 under the television and vector spaceships in every arcade, and its fall in 1983 took the American industry with it.",
  ["Pong", "Breakout (video game)", "Asteroids (video game)", "Missile Command", "Centipede (video game)", "Tempest (video game)", "Star Wars (1983 video game)", "Marble Madness", "Gauntlet (1985 video game)", "Paperboy (video game)", "Tempest 2000"]),
 ("midway", "Williams and Midway", ["Williams", "Williams Electronics", "Midway", "Midway Games", "Bally Midway", "Midway Manufacturing", "Williams Entertainment"], "Midway Games", 1958, "United States",
  "Chicago's pinball makers built the loudest, fastest and hardest arcade games in America. Defender, Robotron and Joust came first; Mortal Kombat and NBA Jam came later and caused a fuss.",
  ["Defender (1981 video game)", "Robotron: 2084", "Joust (video game)", "Sinistar", "Spy Hunter", "Rampage (1986 video game)", "Smash TV", "Mortal Kombat (1992 video game)", "NBA Jam (1993 video game)", "Mortal Kombat II", "Cruis'n USA"]),
 ("core-design", "Core Design", ["Core", "Core Design Ltd", "Core Design Ltd."], "Core Design", 1988, "United Kingdom",
  "A Derby studio of former Gremlin staff that made handsome Amiga action games and showed off the Mega-CD. Then came an archaeologist with twin pistols.",
  ["Rick Dangerous", "Rick Dangerous 2", "Chuck Rock", "Heimdall (video game)", "Thunderhawk (video game)", "Wonder Dog (video game)", "Banshee (video game)", "Tomb Raider (1996 video game)", "Tomb Raider II", "Fighting Force"]),
 ("dma-design", "DMA Design", ["DMA", "DMA Design Ltd", "DMA Design Limited", "Rockstar North"], "Rockstar North", 1987, "United Kingdom",
  "Dundee's DMA Design is remembered for two ideas: marching green-haired creatures to safety, and stealing cars. Few studios have had even one as good.",
  ["Menace (video game)", "Blood Money (video game)", "Lemmings (video game)", "Oh No! More Lemmings", "Walker (video game)", "Lemmings 2: The Tribes", "Unirally", "Grand Theft Auto (video game)", "Body Harvest", "Space Station Silicon Valley"]),
 ("delphine", "Delphine Software", ["Delphine", "Delphine Software International"], "Delphine Software International", 1988, "France",
  "The Paris studio that gave games a French cinema's eye. Another World and Flashback told their stories without a word of text, in animation that still looks graceful.",
  ["Future Wars", "Operation Stealth", "Cruise for a Corpse", "Another World (video game)", "Flashback (1992 video game)", "Fade to Black (video game)", "Moto Racer"]),
 ("infogrames", "Infogrames", ["Infogrames Entertainment", "Infogrames Europe", "Infogrames Multimedia"], "Infogrames", 1983, "France",
  "The armadillo from Lyon. Infogrames published stylish, peculiar French games, among them the haunted house that founded survival horror, before buying half the industry.",
  ["North & South (video game)", "Alpha Waves", "Alone in the Dark (1992 video game)", "Alone in the Dark 2 (video game)", "Asterix & Obelix (video game)", "V-Rally", "Outcast (video game)"]),
 ("thalamus", "Thalamus", ["Thalamus Ltd"], "Thalamus Ltd", 1986, "United Kingdom",
  "The games label of the people behind Zzap!64 magazine, and it showed. Thalamus released only a handful of Commodore 64 games and nearly all are still talked about.",
  ["Sanxion", "Delta (video game)", "Quedex", "Hunter's Moon (video game)", "Armalyte", "Creatures (1990 video game)", "Creatures II: Torture Trouble"]),
 ("westwood", "Westwood Studios", ["Westwood", "Westwood Associates", "Westwood Studios, Inc."], "Westwood Studios", 1985, "United States",
  "From a Las Vegas garage, Westwood wrote the rules of real-time strategy with Dune II and then sold millions with tanks, harvesters and wonderfully hammy video briefings.",
  ["Eye of the Beholder (video game)", "Dune II", "The Legend of Kyrandia", "Lands of Lore: The Throne of Chaos", "Command & Conquer (1995 video game)", "Command & Conquer: Red Alert", "Blade Runner (1997 video game)", "Command & Conquer: Tiberian Sun"]),
 ("irem", "Irem", ["Irem Corp.", "Irem Corporation", "IREM"], "Irem", 1974, "Japan",
  "Irem made shooters that had to be learned, not just played. R-Type's Force pod and giant bosses set the pattern for a decade of side-scrolling shoot 'em ups.",
  ["Moon Patrol", "Kung-Fu Master (video game)", "R-Type", "Vigilante (video game)", "R-Type II", "Image Fight", "In the Hunt", "R-Type Delta"]),
 ("data-east", "Data East", ["Data East Corporation", "Data East USA", "Data East Corp."], "Data East", 1976, "Japan",
  "A cheerful second-row arcade maker with a gift for a hook: a chef chased by sausages, a karate bout scored by a judge, two bad dudes rescuing the president.",
  ["BurgerTime", "Karate Champ", "Karnov", "Bad Dudes Vs. DragonNinja", "RoboCop (1988 video game)", "Sly Spy", "Joe & Mac", "Windjammers (video game)", "Magical Drop III"]),
]

LOGOS = {
 "Psygnosis": "Psygnosis.png", "Bullfrog Productions": "Bullfrog-logo.svg", "Activision": "Activision.svg", "MicroProse": "MicroProse.svg",
 "Id Software": "Id Software.svg", "Midway Games": "Midway Games logo.svg", "Core Design": "Classic Core Design LTD log.png",
 "Infogrames": "Infogrames Entertainment.png", "Westwood Studios": "Westwood Studios 1994.svg",
}

def api(site, **params):
    params.update(format="json", formatversion="2")
    url = f"https://{site}/w/api.php?" + urllib.parse.urlencode(params)
    for attempt in range(4):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": UA}), timeout=40) as r:
                return json.load(r)
        except Exception as e:  # a slow answer is tried again
            print("retrying:", e, file=sys.stderr)
            time.sleep(5 + attempt * 10)
    raise SystemExit("no answer from " + url)

def wikitext(titles):
    """title asked for -> (title found, wikitext). With --cache FILE the articles are kept between runs."""
    cache = sys.argv[sys.argv.index("--cache") + 1] if "--cache" in sys.argv else None
    out = {}
    if cache:
        try:
            out = {k: tuple(v) for k, v in json.load(open(cache, encoding="utf-8")).items()}
        except OSError:
            pass
    titles = [t for t in titles if t not in out]
    for i in range(0, len(titles), 40):
        chunk = titles[i:i + 40]
        data = api("en.wikipedia.org", action="query", prop="revisions", rvprop="content", rvslots="main", redirects="1", titles="|".join(chunk))
        q = data["query"]
        norm = {n["from"]: n["to"] for n in q.get("normalized", [])}
        red = {r["from"]: r["to"] for r in q.get("redirects", [])}
        pages = {p["title"]: p for p in q["pages"]}
        for t in chunk:
            to = norm.get(t, t)
            to = red.get(to, to)
            p = pages.get(to)
            if p and not p.get("missing"):
                out[t] = (to, p["revisions"][0]["slots"]["main"]["content"])
        time.sleep(1.5)
    if cache:
        json.dump(out, open(cache, "w", encoding="utf-8"))
    return out

REVIEWERS = {
 "1UP": "1Up.com", "AllGame": "AllGame", "Allgame": "AllGame", "CVG": "Computer and Video Games", "CGW": "Computer Gaming World", "Crash": "Crash",
 "Edge": "Edge", "EGM": "Electronic Gaming Monthly", "EuroG": "Eurogamer", "Fam": "Famitsu", "GI": "Game Informer", "GamePro": "GamePro", "GameRev": "GameRevolution",
 "GSpot": "GameSpot", "GSpy": "GameSpy", "IGN": "IGN", "NGen": "Next Generation", "NP": "Nintendo Power", "OPM": "Official PlayStation Magazine", "PCGUK": "PC Gamer (UK)",
 "PCGUS": "PC Gamer (US)", "PCZone": "PC Zone", "SUser": "Sinclair User", "YSinclair": "Your Sinclair", "Zzap": "Zzap!64", "MM": "Mean Machines", "MMS": "Mean Machines Sega",
 "ONM": "Official Nintendo Magazine", "N64": "N64 Magazine", "GT": "GameTrailers", "GameFan": "GameFan", "Dragon": "Dragon", "ACE": "ACE", "Amstrad Action": "Amstrad Action",
 "AAction": "Amstrad Action", "TGM": "The Games Machine", "ST": "Sega Saturn Magazine", "SSM": "Sega Saturn Magazine", "MaxPC": "Maximum PC", "CGM": "Computer Games Magazine",
 "PSM": "PSM", "Play": "Play", "TX": "Team Xbox", "VG": "VideoGamer.com", "PALGN": "PALGN", "Hyper": "Hyper", "RPG": "RPGamer", "MegaTech": "MegaTech", "Sega Force": "Sega Force",
 "TOT": "Total!", "SMS": "Super Play", "SP": "Super Play", "VSM": "Video Games (DE)", "JXV": "Jeuxvideo.com", "Joystick": "Joystick", "Gen4": "Génération 4", "Tilt": "Tilt",
 "AmigaPower": "Amiga Power", "AP": "Amiga Power", "CU": "CU Amiga", "AF": "Amiga Format", "AC": "Amiga Computing", "AA": "Amiga Action", "TheOne": "The One", "ZERO": "Zero", "Zero": "Zero",
 "YC": "Your Computer", "CCI": "Commodore Computing International", "CF": "Commodore Format", "CUser": "Commodore User", "ZXC": "ZX Computing", "PCS": "Personal Computer Games",
 "STF": "ST Format", "STA": "ST Action", "PCFormat": "PC Format", "PCF": "PC Format", "PCP": "PC PowerPlay", "Raze": "Raze", "SegaPro": "Sega Pro", "SegaPower": "Sega Power", "GMaster": "GamesMaster",
 "GamesMaster": "GamesMaster", "GM": "GamesMaster", "Arcade": "Arcade", "Cons+": "Consoles +", "MGS": "Mega", "Mega": "Mega", "CRASH": "Crash", "GamesTM": "GamesTM", "RG": "Retro Gamer",
 "Aktueller": "Aktueller Software Markt", "ASM": "Aktueller Software Markt", "PJ": "Power Play", "PowerPlay": "Power Play", "Bad Influence": "Bad Influence!", "NLife": "Nintendo Life",
}

def clean(s):
    s = re.sub(r"<ref[^>]*/>", "", s)
    s = re.sub(r"<ref[^>]*>.*?</ref>", "", s, flags=re.S)
    s = re.sub(r"<!--.*?-->", "", s, flags=re.S)
    s = re.sub(r"\{\{(?:Rating|rating)\|([\d.]+)\|([\d.]+)[^}]*\}\}", r"\1/\2", s)
    s = re.sub(r"\{\{(?:nowrap|nobr|small|abbr)\|([^}|]*)[^}]*\}\}", r"\1", s, flags=re.I)
    s = re.sub(r"\{\{[^{}]*\}\}", "", s)
    s = re.sub(r"\[\[(?:[^\]|]*\|)?([^\]]*)\]\]", r"\1", s)
    s = re.sub(r"'{2,}", "", s)
    s = re.sub(r"<br\s*/?>", "; ", s, flags=re.I)
    s = re.sub(r"<[^>]+>", "", s)
    return re.sub(r"\s+", " ", s).strip(" ;,")

def template(text, name):
    m = re.search(r"\{\{\s*" + name + r"\b", text, flags=re.I)
    if not m:
        return None
    depth, i = 0, m.start()
    while i < len(text):
        if text.startswith("{{", i):
            depth += 1; i += 2
        elif text.startswith("}}", i):
            depth -= 1; i += 2
            if depth == 0:
                return text[m.start():i]
        else:
            i += 1
    return None

def params(tpl):
    """Splits a template on top-level pipes."""
    body, parts, depth, cur, i = tpl[2:-2], [], 0, "", 0
    while i < len(body):
        two = body[i:i + 2]
        if two in ("{{", "[["):
            depth += 1; cur += two; i += 2
        elif two in ("}}", "]]"):
            depth -= 1; cur += two; i += 2
        elif body[i] == "|" and depth == 0:
            parts.append(cur); cur = ""; i += 1
        elif body[i:i+4] == "<ref":
            j = body.find("</ref>", i); k = body.find("/>", i)
            end = (k + 2) if (k != -1 and (j == -1 or k < body.find(">", i) + 1)) else ((j + 6) if j != -1 else len(body))
            cur += body[i:end]; i = end
        else:
            cur += body[i]; i += 1
    parts.append(cur)
    out = {}
    for p in parts[1:]:
        if "=" in p:
            k, v = p.split("=", 1)
            out[k.strip()] = v.strip()
    return out

SCORE = re.compile(r"^(?:\d{1,3}(?:\.\d+)?\s?%|\d{1,3}(?:\.\d+)?\s?/\s?\d{1,4}|[A-F][+-]?|\d(?:\.\d)?\s?(?:out of|of)\s?\d+)$")

def reviews(text):
    tpl = template(text, "Video game reviews")
    if not tpl:
        return []
    p = params(tpl)
    found = []
    def add(by, raw):
        raw = clean(raw)
        # One score per source: the first given (several machines are often listed together).
        for piece in re.split(r";|\n", raw):
            piece = re.sub(r"^\(?[A-Za-z0-9 /.'-]+\)?:\s*", "", piece.strip())
            piece = re.sub(r"\s*\([^)]*\)\s*$", "", piece).strip()
            if SCORE.match(piece) and by and len(by) < 40:
                piece = re.sub(r"\s?/\s?", "/", piece)
                if not any(f["by"] == by for f in found):
                    found.append({"by": by, "score": piece})
                return
    for k, v in p.items():
        base = k.split("_")[0]
        if base in REVIEWERS and v:
            add(REVIEWERS[base], v)
    for k, v in p.items():
        m = re.match(r"rev(\d+)$", k)
        if not (m and v):
            continue
        n = m.group(1)
        # The score is in revNScore, or in revN_MACHINE when the table has a column per machine.
        scores = [p[s] for s in p if (s == f"rev{n}Score" or s.startswith(f"rev{n}_")) and p[s]]
        for s in scores:
            before = len(found)
            add(clean(v), s)
            if len(found) > before:
                break
    # Awards of the day: a Crash Smash, a Zzap!64 Sizzler.
    for k, v in p.items():
        m = re.match(r"award(\d+)$", k)
        pub = clean(p.get(f"award{m.group(1)}Pub", "")) if m else ""
        prize = clean(v).split(";")[0].strip() if m else ""
        if pub and prize and len(prize) <= 40 and len(pub) < 40 and not re.search(r"\b(19|20)\d\d\b|Top \d|Best|#\d|All Time|Greatest", prize) and not any(f["by"] == pub for f in found):
            found.append({"by": pub, "score": prize})
    return found[:14]

# Written long after the games came out: left off games from before these outlets existed.
LATER = {"Eurogamer", "Nintendo Life", "Retro Gamer", "AllGame", "GameSpy", "IGN", "GameSpot", "GamesTM", "VideoGamer.com", "GameTrailers", "Jeuxvideo.com",
         "1Up.com", "GameRevolution", "PALGN", "Team Xbox", "The Video Games Guide", "Hardcore Gaming 101", "USgamer", "Destructoid", "Kotaku", "Polygon",
         "TouchArcade", "Pocket Gamer", "Push Square", "Digital Spy", "Metro", "The Guardian", "Gamezebo", "Slide to Play", "148Apps", "Common Sense Media"}

def year(text, founded=0):
    m = re.search(r"\{\{\s*Short description\s*\|[^}]*?\b(19[5-9]\d|20[0-2]\d)\b", text, flags=re.I)
    if m:
        return int(m.group(1))
    box = template(text, "Infobox video game") or ""
    p = params(box) if box else {}
    rel = clean_refs(p.get("released", "") or p.get("release", "") or p.get("first release date", "") or p.get("first_release_date", ""))
    years = [int(y) for y in re.findall(r"\b(19[5-9]\d|20[0-2]\d)\b", rel)]
    # A year before the publisher existed belongs to something else the article mentions.
    years = [y for y in years if y >= founded] or years
    return min(years) if years else None

def clean_refs(s):
    s = re.sub(r"<ref[^>]*/>", "", s)
    return re.sub(r"<ref[^>]*>.*?</ref>", "", s, flags=re.S)

def main():
    wanted = []
    for p in P:
        for g in p[7]:
            wanted.append(g.split("|")[-1])
    texts = wikitext(sorted(set(wanted)))
    problems = []

    # Logos: the picture of the publisher's article, kept only when it is hosted on Wikimedia Commons.
    logo = {}
    info = api("en.wikipedia.org", action="query", prop="pageimages", piprop="name", redirects="1", titles="|".join(p[3] for p in P), pilimit="50")
    red = {r["to"]: r["from"] for r in info["query"].get("redirects", [])}
    names = {red.get(pg["title"], pg["title"]): pg.get("pageimage") for pg in info["query"]["pages"]}
    files = sorted({"File:" + n for n in names.values() if n})
    for i in range(0, len(files), 40):
        c = api("commons.wikimedia.org", action="query", prop="imageinfo", iiprop="extmetadata", titles="|".join(files[i:i + 40]))
        norm = {n["to"]: n["from"] for n in c["query"].get("normalized", [])}
        for pg in c["query"]["pages"]:
            if not pg.get("missing") and pg.get("imageinfo"):
                meta = pg["imageinfo"][0].get("extmetadata", {})
                lic = meta.get("LicenseShortName", {}).get("value", "")
                logo[norm.get(pg["title"], pg["title"])[5:].replace(" ", "_")] = lic

    # Where the article's own picture is not a logo on Commons, look through the article's other pictures for one.
    searched = {}
    need = []
    for p in P:
        mine = (names.get(p[3]) or "").replace(" ", "_")
        if mine in logo and "logo" in mine.lower():
            continue
        names[p[3]] = None  # a photograph of the offices is not a logo
        need.append(p)
    cont = {}
    used = {}
    while need:
        d = api("en.wikipedia.org", action="query", prop="images", imlimit="500", redirects="1", titles="|".join(p[3] for p in need), **cont)
        back = {r["to"]: r["from"] for r in d["query"].get("redirects", [])}
        for pg in d["query"]["pages"]:
            used.setdefault(back.get(pg["title"], pg["title"]), []).extend(i["title"][5:] for i in pg.get("images", []))
        if "continue" not in d:
            break
        cont = d["continue"]
        time.sleep(2)
    for p in need:
        words = [w.lower() for w in re.findall(r"[A-Za-z0-9]+", re.sub(r"^The | \(.*\)$", "", p[1]))][:2]
        for f in used.get(p[3], []):
            low = f.lower()
            if "logo" in low and all(w in low for w in words) and re.search(r"\.(svg|png)$", low):
                searched[p[3]] = f
                break
    files = ["File:" + f for f in searched.values()]
    for i in range(0, len(files), 40):
        c = api("commons.wikimedia.org", action="query", prop="imageinfo", iiprop="extmetadata", titles="|".join(files[i:i + 40]))
        for pg in c["query"]["pages"]:
            if not pg.get("missing") and pg.get("imageinfo"):
                logo[pg["title"][5:].replace(" ", "_")] = pg["imageinfo"][0].get("extmetadata", {}).get("LicenseShortName", {}).get("value", "")
    names.update(searched)
    # Chosen by hand from the pictures the article uses, where no file there is named as a logo.
    names.update({k: v for k, v in LOGOS.items() if not names.get(k)})
    # A logo that is not on Commons is kept by English Wikipedia itself.
    local = {}
    rest = ["File:" + n for n in names.values() if n and n.replace(" ", "_") not in logo]
    for i in range(0, len(rest), 40):
        c = api("en.wikipedia.org", action="query", prop="imageinfo", iiprop="url", titles="|".join(rest[i:i + 40]))
        for pg in c["query"]["pages"]:
            if pg.get("imageinfo") and "commons" not in pg["imageinfo"][0].get("descriptionurl", ""):
                local[pg["title"][5:].replace(" ", "_")] = True
            elif pg.get("imageinfo"):
                logo[pg["title"][5:].replace(" ", "_")] = "Wikimedia Commons"

    out = []
    for pid, name, aliases, wiki, founded, country, bio, games in P:
        gs = []
        for g in games:
            shown, _, title = g.rpartition("|")
            title = title or g
            if title not in texts:
                problems.append(f"{name}: no article '{title}'")
                continue
            real, text = texts[title]
            if re.search(r"\{\{\s*(disambiguation|dab|set index)", text, flags=re.I) or "may refer to:" in text[:400]:
                problems.append(f"{name}: '{title}' is a disambiguation page")
                continue
            shown = re.sub(r"\s*\([^)]*\)$", "", shown or title)
            y = year(text, founded if founded > 1970 else 0)
            r = [x for x in reviews(text) if not (x["by"] in LATER and (y or 0) < 1997)][:6]
            if not r:
                problems.append(f"{name}: no review scores for '{real}'")
            gs.append({"title": shown, "year": y, "wikipedia": real, "reviews": r})
        gs.sort(key=lambda x: (x["year"] or 9999))
        file = names.get(wiki)
        entry = {"id": pid, "name": name, "aliases": aliases, "founded": founded, "country": country, "bio": bio, "wikipedia": wiki, "games": gs}
        key = (file or "").replace(" ", "_")
        if file and key in logo:
            entry["logo"] = file
            entry["logoSite"] = "commons"
        elif file and key in local:
            entry["logo"] = file
            entry["logoSite"] = "en"
        else:
            problems.append(f"{name}: no logo on Commons ({file})")
        out.append(entry)
    out.sort(key=lambda e: re.sub(r"^The ", "", e["name"]).lower())
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"source": "Review scores and years are facts gathered from English Wikipedia's articles on each game.", "publishers": out}, f, ensure_ascii=False, indent=1)
    print(len(out), "publishers,", sum(len(e["games"]) for e in out), "games,", sum(1 for e in out for g in e["games"] if g["reviews"]), "with scores,", sum(1 for e in out if "logo" in e), "logos")
    print("\n".join(problems))

if __name__ == "__main__":
    main()
