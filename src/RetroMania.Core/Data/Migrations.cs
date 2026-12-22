namespace RetroMania.Core.Data;

/// <summary>Numbered schema scripts. PRAGMA user_version records the last one applied.</summary>
internal static class Migrations
{
    public static readonly string[] Scripts =
    [
        // 1: initial catalogue
        """
        CREATE TABLE Platform (
            Id TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            Maker TEXT NOT NULL,
            Year INTEGER,
            Accent TEXT NOT NULL,
            SortOrder INTEGER NOT NULL
        );

        CREATE TABLE LibraryRoot (
            Id INTEGER PRIMARY KEY,
            VolumeSerial TEXT NOT NULL,
            VolumeLabel TEXT,
            PathOnVolume TEXT NOT NULL,
            LastDriveRoot TEXT NOT NULL,
            IsManaged INTEGER NOT NULL DEFAULT 0,
            UNIQUE (VolumeSerial, PathOnVolume)
        );

        CREATE TABLE Game (
            Id INTEGER PRIMARY KEY,
            PlatformId TEXT NOT NULL REFERENCES Platform(Id),
            Title TEXT NOT NULL,
            SortTitle TEXT NOT NULL,
            Region TEXT,
            Tags TEXT,
            Year INTEGER,
            Publisher TEXT,
            Developer TEXT,
            Genre TEXT,
            Players INTEGER,
            Description TEXT,
            Serial TEXT,
            IsFavourite INTEGER NOT NULL DEFAULT 0,
            PlayCount INTEGER NOT NULL DEFAULT 0,
            PlaySeconds INTEGER NOT NULL DEFAULT 0,
            LastPlayed TEXT,
            AddedAt TEXT NOT NULL,
            Emulator TEXT,
            Core TEXT
        );
        CREATE INDEX IX_Game_Platform_Sort ON Game (PlatformId, SortTitle);
        CREATE INDEX IX_Game_Sort ON Game (SortTitle);
        CREATE INDEX IX_Game_LastPlayed ON Game (LastPlayed);

        CREATE TABLE GameFile (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            RootId INTEGER NOT NULL REFERENCES LibraryRoot(Id),
            RelativePath TEXT NOT NULL,
            Size INTEGER NOT NULL,
            Crc32 TEXT,
            DiscNumber INTEGER,
            UNIQUE (RootId, RelativePath)
        );
        CREATE INDEX IX_GameFile_Game ON GameFile (GameId);
        CREATE INDEX IX_GameFile_Crc ON GameFile (Crc32);

        CREATE TABLE PlaySession (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            StartedAt TEXT NOT NULL,
            Seconds INTEGER NOT NULL,
            Emulator TEXT
        );

        CREATE TABLE Setting (
            Key TEXT PRIMARY KEY,
            Value TEXT
        );

        CREATE VIRTUAL TABLE GameSearch USING fts5 (
            Title, Publisher, Developer,
            content = 'Game', content_rowid = 'Id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER Game_ai AFTER INSERT ON Game BEGIN
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer) VALUES (new.Id, new.Title, new.Publisher, new.Developer);
        END;
        CREATE TRIGGER Game_ad AFTER DELETE ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer) VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer);
        END;
        CREATE TRIGGER Game_au AFTER UPDATE OF Title, Publisher, Developer ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer) VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer);
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer) VALUES (new.Id, new.Title, new.Publisher, new.Developer);
        END;
        """,

        // 2: metadata, artwork and categories (Phase 2)
        """
        ALTER TABLE Game ADD COLUMN DbName TEXT;
        ALTER TABLE Game ADD COLUMN Series TEXT;
        ALTER TABLE Game ADD COLUMN Rating INTEGER;
        ALTER TABLE Game ADD COLUMN MetaState INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE Game ADD COLUMN MetaUpdatedAt TEXT;
        ALTER TABLE Game ADD COLUMN IgdbId INTEGER;
        ALTER TABLE Game ADD COLUMN ScreenScraperId INTEGER;
        CREATE INDEX IX_Game_MetaState ON Game (MetaState);
        CREATE INDEX IX_Game_Year ON Game (Year);

        CREATE TABLE Media (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            Type TEXT NOT NULL,
            File TEXT NOT NULL,
            Thumb TEXT,
            Source TEXT NOT NULL,
            Width INTEGER NOT NULL,
            Height INTEGER NOT NULL,
            UNIQUE (GameId, Type)
        );

        CREATE TABLE Category (
            Id INTEGER PRIMARY KEY,
            Kind TEXT NOT NULL,
            Name TEXT NOT NULL COLLATE NOCASE,
            UNIQUE (Kind, Name)
        );
        CREATE TABLE GameCategory (
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            CategoryId INTEGER NOT NULL REFERENCES Category(Id) ON DELETE CASCADE,
            IsUser INTEGER NOT NULL DEFAULT 0,
            IsHidden INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (GameId, CategoryId)
        ) WITHOUT ROWID;
        CREATE INDEX IX_GameCategory_Category ON GameCategory (CategoryId, GameId);

        DROP TRIGGER Game_ai;
        DROP TRIGGER Game_ad;
        DROP TRIGGER Game_au;
        DROP TABLE GameSearch;
        CREATE VIRTUAL TABLE GameSearch USING fts5 (
            Title, Publisher, Developer, Genre, Series,
            content = 'Game', content_rowid = 'Id',
            tokenize = 'unicode61 remove_diacritics 2'
        );
        CREATE TRIGGER Game_ai AFTER INSERT ON Game BEGIN
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer, Genre, Series)
            VALUES (new.Id, new.Title, new.Publisher, new.Developer, new.Genre, new.Series);
        END;
        CREATE TRIGGER Game_ad AFTER DELETE ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer, Genre, Series)
            VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer, old.Genre, old.Series);
        END;
        CREATE TRIGGER Game_au AFTER UPDATE OF Title, Publisher, Developer, Genre, Series ON Game BEGIN
            INSERT INTO GameSearch (GameSearch, rowid, Title, Publisher, Developer, Genre, Series)
            VALUES ('delete', old.Id, old.Title, old.Publisher, old.Developer, old.Genre, old.Series);
            INSERT INTO GameSearch (rowid, Title, Publisher, Developer, Genre, Series)
            VALUES (new.Id, new.Title, new.Publisher, new.Developer, new.Genre, new.Series);
        END;
        INSERT INTO GameSearch (GameSearch) VALUES ('rebuild');
        """,

        // 3: per-game display settings and BIOS files (Phase 3)
        """
        ALTER TABLE Game ADD COLUMN Display TEXT;

        CREATE TABLE BiosFile (
            Md5 TEXT PRIMARY KEY,
            FileName TEXT NOT NULL,
            Size INTEGER NOT NULL,
            SourcePath TEXT,
            AddedAt TEXT NOT NULL
        );
        """,

        // 4: arcade clones in a merged set share their parent's zip, so a file can belong to more than one game (Phase 4)
        """
        CREATE TABLE GameFile_new (
            Id INTEGER PRIMARY KEY,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            RootId INTEGER NOT NULL REFERENCES LibraryRoot(Id),
            RelativePath TEXT NOT NULL,
            Size INTEGER NOT NULL,
            Crc32 TEXT,
            DiscNumber INTEGER
        );
        INSERT INTO GameFile_new (Id, GameId, RootId, RelativePath, Size, Crc32, DiscNumber)
            SELECT Id, GameId, RootId, RelativePath, Size, Crc32, DiscNumber FROM GameFile;
        DROP TABLE GameFile;
        ALTER TABLE GameFile_new RENAME TO GameFile;
        CREATE INDEX IX_GameFile_Game ON GameFile (GameId);
        CREATE INDEX IX_GameFile_Crc ON GameFile (Crc32);
        CREATE INDEX IX_GameFile_Path ON GameFile (RootId, RelativePath);
        CREATE INDEX IX_Game_Serial ON Game (PlatformId, Serial);
        """,

        // 5: the game's RetroAchievements id, once looked for (V2.0 Task 17)
        """
        ALTER TABLE Game ADD COLUMN RaGameId INTEGER;
        ALTER TABLE Game ADD COLUMN RaMatch TEXT;
        """,

        // 6: intelligent game lists (V2.0 Task 18)
        """
        CREATE TABLE GameList (
            Id INTEGER PRIMARY KEY,
            Name TEXT NOT NULL,
            Prompt TEXT NOT NULL,
            Rules TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            SortOrder INTEGER NOT NULL DEFAULT 0
        );
        """,

        // 7: games taken out as duplicates, kept so imports skip their files and they can be brought back (V2.0 Task 19)
        """
        CREATE TABLE RemovedGame (
            Id INTEGER PRIMARY KEY,
            PlatformId TEXT NOT NULL,
            Title TEXT NOT NULL,
            Region TEXT,
            KeptTitle TEXT NOT NULL,
            RemovedAt TEXT NOT NULL,
            Game TEXT NOT NULL,
            Files TEXT NOT NULL
        );
        CREATE TABLE RemovedFile (
            RemovedId INTEGER NOT NULL REFERENCES RemovedGame (Id) ON DELETE CASCADE,
            RootId INTEGER NOT NULL,
            RelativePath TEXT NOT NULL
        );
        CREATE INDEX IX_RemovedFile ON RemovedFile (RemovedId);
        """,

        // 8: catalogs get a shelf of their own: the Media Pack's were filed under Books
        """
        INSERT OR IGNORE INTO Platform (Id, Name, Maker, Year, Accent, SortOrder)
            VALUES ('catalogs', 'Catalogs', 'Reading', 1981, '#FB923C', 0);
        UPDATE Game SET PlatformId = 'catalogs'
        WHERE PlatformId = 'books'
          AND Id IN (SELECT GameId FROM GameFile WHERE RelativePath LIKE 'Catalogs\%' ESCAPE '|');
        """,

        // 9: modern retro games: new games for old machines and remakes for Windows, marked so a page can show just them
        """
        ALTER TABLE Game ADD COLUMN IsModern INTEGER NOT NULL DEFAULT 0;
        UPDATE Game SET IsModern = 1 WHERE PlatformId = 'remakes';
        """,

        // 10: a game whose details the user edited by hand: look-ups leave them alone
        """
        ALTER TABLE Game ADD COLUMN IsEdited INTEGER NOT NULL DEFAULT 0;
        """,

        // 11: which Amiga chipset a game is for (OCS, ECS or AGA); worked out for older imports at the next start
        """
        ALTER TABLE Game ADD COLUMN Chipset TEXT;
        """,

        // 12: where a game's description came from, so stand-in sources can be told from the games databases.
        // Older games are labelled by their best guess: the database that matched them.
        """
        ALTER TABLE Game ADD COLUMN InfoSource TEXT;
        UPDATE Game SET InfoSource = CASE
                WHEN IsEdited = 1 THEN 'you'
                WHEN PlatformId = 'steam' THEN 'Steam'
                WHEN PlatformId = 'gog' THEN 'GOG'
                WHEN ScreenScraperId IS NOT NULL THEN 'ScreenScraper'
                WHEN IgdbId IS NOT NULL THEN 'IGDB'
            END
        WHERE IFNULL(Description, '') <> '';
        """,

        // 13: the user's own notes on a game and the manual they attached, shown in the Game Companion
        """
        CREATE TABLE IF NOT EXISTS GameNote (
            GameId INTEGER PRIMARY KEY REFERENCES Game(Id) ON DELETE CASCADE,
            Notes TEXT,
            Manual TEXT
        );
        """,

        // 14: journeys, guided tours through games in the library; a stop goes when its game does
        """
        CREATE TABLE IF NOT EXISTS Journey (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL,
            Intro TEXT NOT NULL DEFAULT '',
            Prompt TEXT NOT NULL DEFAULT '',
            CreatedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS JourneyStop (
            JourneyId INTEGER NOT NULL REFERENCES Journey(Id) ON DELETE CASCADE,
            Position INTEGER NOT NULL,
            GameId INTEGER NOT NULL REFERENCES Game(Id) ON DELETE CASCADE,
            Note TEXT NOT NULL DEFAULT '',
            PRIMARY KEY (JourneyId, Position)
        );
        """,
    ];
}
