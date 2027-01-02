/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// The saved sessions of one game. Each session has two files, and every save overwrites the one that does not hold
    /// the newest readable save, so an interrupted save always leaves the one before it.
    /// </summary>
    public sealed class GameSessionStore
    {
        public const int MaxSessions = 10;

        private const string FileExtension = ".json";
        private static readonly string[] Slots = { ".a", ".b" };

        private readonly string _directory;
        private readonly Action<string, string> _writeFile;

        /// <param name="directory">The folder for the sessions of this game, which the first save creates.</param>
        /// <param name="writeFile">Writes text to a path; replaced by tests to interrupt a save.</param>
        public GameSessionStore(string directory, Action<string, string> writeFile = null)
        {
            _directory = directory;
            _writeFile = writeFile ?? WriteFile;
        }

        private enum SaveState
        {
            Missing,
            Damaged,
            NewerVersion,
            Readable
        }

        private readonly struct Save
        {
            public Save(SaveState state, GameSession session = null)
            {
                State = state;
                Session = session;
            }

            public SaveState State { get; }
            public GameSession Session { get; }
        }

        /// <summary>The sessions that can be loaded, starting with the one that was saved last.</summary>
        public IReadOnlyList<GameSession> List() => Ids().Select(Read).Where(session => session != null)
            .OrderByDescending(session => session.SavedAt).ToList();

        /// <returns>The newest readable save of the session, or null if it cannot be loaded.</returns>
        public GameSession Read(string id)
        {
            var saves = ReadSlots(id);
            return saves.Any(save => save.State == SaveState.NewerVersion) ? null : Newest(saves);
        }

        /// <exception cref="IOException">The session could not be saved; the save before it is unchanged.</exception>
        /// <exception cref="UnauthorizedAccessException">The folder cannot be written to.</exception>
        public void Write(GameSession session)
        {
            Directory.CreateDirectory(_directory);
            var saves = ReadSlots(session.Id);
            var newest = Newest(saves);
            var slot = newest != null && ReferenceEquals(saves[0].Session, newest) ? 1 : 0;
            _writeFile(PathOf(session.Id, slot), session.ToJson());
        }

        /// <summary>
        /// Removes the sessions that were saved longest ago, beyond the number that is kept. The original of a kept
        /// session also stays, in case its game gets back what was missing.
        /// </summary>
        public void Prune()
        {
            var sessions = new List<(string Id, string OriginalId, DateTime SavedAt)>();
            foreach (var id in Ids())
            {
                var saves = ReadSlots(id);
                // This version cannot tell what a newer one saved, so it is not this version's to remove
                if (saves.Any(save => save.State == SaveState.NewerVersion))
                    continue;
                var newest = Newest(saves);
                sessions.Add((id, newest?.OriginalId, newest?.SavedAt ?? DateTime.MinValue));
            }

            var ordered = sessions.OrderByDescending(session => session.SavedAt).ToList();
            var originals = ordered.Take(MaxSessions).Select(session => session.OriginalId).ToHashSet();
            foreach (var session in ordered.Skip(MaxSessions).Where(session => !originals.Contains(session.Id)))
                for (var slot = 0; slot < Slots.Length; slot++)
                    File.Delete(PathOf(session.Id, slot));
        }

        private string PathOf(string id, int slot) => Path.Combine(_directory, id + Slots[slot] + FileExtension);

        private IEnumerable<string> Ids()
        {
            if (!Directory.Exists(_directory))
                return Enumerable.Empty<string>();
            return Directory.GetFiles(_directory, "*" + FileExtension)
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => Slots.Any(slot => name.EndsWith(slot, StringComparison.Ordinal)))
                .Select(Path.GetFileNameWithoutExtension)
                .Distinct();
        }

        private Save[] ReadSlots(string id) => Slots.Select((_, slot) => ReadSlot(id, slot)).ToArray();

        private Save ReadSlot(string id, int slot)
        {
            var path = PathOf(id, slot);
            if (!File.Exists(path))
                return new Save(SaveState.Missing);
            try
            {
                var session = GameSession.FromJson(File.ReadAllText(path));
                return session.Id == id ? new Save(SaveState.Readable, session) : new Save(SaveState.Damaged);
            }
            catch (NotSupportedException)
            {
                return new Save(SaveState.NewerVersion);
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException
                                          or FormatException or ArgumentException or OverflowException)
            {
                return new Save(SaveState.Damaged);
            }
        }

        private static GameSession Newest(IEnumerable<Save> saves) => saves
            .Where(save => save.State == SaveState.Readable).Select(save => save.Session)
            .OrderByDescending(session => session.Sequence).FirstOrDefault();

        private static void WriteFile(string path, string text)
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var bytes = new UTF8Encoding(false).GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            // The app can be ended right after this, so do not leave the save waiting in memory
            stream.Flush(true);
        }
    }
}
