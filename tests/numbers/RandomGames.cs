using System;
using System.Collections.Generic;
using System.Linq;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// A host and two guests change numbers at random, with delay and sometimes a death.
// In the end all must have the same numbers.
internal static class RandomGames
{
    private const int Games = 3000, Steps = 120;

    public static void Run()
    {
        var wrong = 0;
        for (var seed = 0; seed < Games; seed++)
        {
            var problem = new Game(seed).Play();
            if (problem != null && wrong++ < 3) Console.WriteLine($"   seed {seed}: {problem}");
        }

        Check($"{Games} random games end with the same numbers for everyone, and no money is lost or doubled ({wrong} wrong)", wrong == 0);
    }

    private sealed class Guest
    {
        public readonly GuestNumbers Numbers = new();
        public readonly Queue<NumberChange> ToHost = new();
        public readonly Queue<(int Era, int Done, List<(NumberKey, int)> Values, bool All)> FromHost = new();
        public Dictionary<NumberKey, int> Shown;
        public int Told;
    }

    private sealed class Game
    {
        private const int HostPlayer = -1;
        private static readonly NumberKey Flag = new(NumberKind.Statistic, "door");
        private static readonly NumberKey Count = new(NumberKind.Statistic, "submitted");

        private readonly Random _random;
        private readonly Dictionary<NumberKey, int> _saved = new() { [Cash] = 1000, [Count] = 5, [Skill] = 1 };
        private readonly HostNumbers _host = new();
        private readonly Guest[] _guests = { new(), new() };
        private readonly int _deathAt;
        private readonly List<int> _notBack; // who still has to load the save, in order
        private readonly HashSet<int> _back = new();
        private Dictionary<NumberKey, int> _hostShown;
        private bool _sentAll = true;
        private long _earned;

        public Game(int seed)
        {
            _random = new Random(seed);
            _hostShown = new(_saved);
            _host.Reset(_saved);
            foreach (var guest in _guests)
            {
                guest.Numbers.Expect(0);
                guest.Shown = new(_saved);
                Write(guest.Shown, guest.Numbers.Loaded(0, guest.Shown));
            }

            _deathAt = _random.Next(3) == 0 ? _random.Next(20, 80) : int.MaxValue;
            _notBack = new[] { HostPlayer, 0, 1 }.OrderBy(_ => _random.Next()).ToList();
        }

        // Returns what's wrong, or null
        public string Play()
        {
            for (var step = 0; step < Steps; step++)
            {
                var player = _random.Next(3) - 1;
                var died = step >= _deathAt;
                if (died && _notBack.Count > 0 && _random.Next(4) == 0)
                {
                    GoBack();
                    continue;
                }

                if (!died || _back.Contains(player)) ChangeSomething(player);
                for (var n = _random.Next(3); n > 0; n--) DeliverSomething();
            }

            while (_deathAt != int.MaxValue && _notBack.Count > 0) GoBack();
            for (var round = 0; round < 6; round++) DeliverAll();

            var same = new[] { Cash, Count, Flag, Skill }.All(key =>
                _guests.All(x => x.Shown.GetValueOrDefault(key) == _hostShown.GetValueOrDefault(key)));
            var expected = _saved[Cash] + _earned;
            if (same && _hostShown[Cash] == expected) return null;
            return $"host {_hostShown[Cash]}, guests {_guests[0].Shown[Cash]} and {_guests[1].Shown[Cash]}, expected {expected}";
        }

        private void ChangeSomething(int player)
        {
            var shown = player == HostPlayer ? _hostShown : _guests[player].Shown;
            var amount = _random.Next(1, 50);
            switch (_random.Next(4))
            {
                case 0:
                    _earned += amount;
                    Change(player, Cash, shown[Cash] + amount, true);
                    break;
                case 1:
                    Change(player, Count, shown[Count] + amount, true);
                    break;
                case 2:
                    Change(player, Flag, 1, false);
                    break;
                case 3:
                    Change(player, Skill, Math.Max(shown[Skill], _random.Next(1, 6)), false);
                    break;
            }
        }

        private void Change(int player, NumberKey key, int value, bool add)
        {
            if (player == HostPlayer)
            {
                _hostShown[key] = value;
                _host.Changed(key, value);
                return;
            }

            var guest = _guests[player];
            guest.Shown[key] = value;
            if (guest.Numbers.Changed(key, value, add) is { } change) guest.ToHost.Enqueue(change);
        }

        private void GoBack()
        {
            var player = _notBack[0];
            _notBack.RemoveAt(0);
            if (_back.Count == 0) _earned = 0;
            _back.Add(player);
            if (player == HostPlayer)
            {
                _hostShown = new(_saved);
                Write(_hostShown, _host.Restored(_hostShown));
                _sentAll = false;
                return;
            }

            var guest = _guests[player];
            guest.Shown = new(_saved);
            Write(guest.Shown, guest.Numbers.Restored(guest.Shown));
        }

        private void DeliverSomething()
        {
            switch (_random.Next(5))
            {
                case 0:
                    DeliverToHost(0);
                    break;
                case 1:
                    DeliverToHost(1);
                    break;
                case 2:
                    SendNumbers();
                    break;
                case 3:
                    DeliverToGuest(0);
                    break;
                case 4:
                    DeliverToGuest(1);
                    break;
            }
        }

        private void DeliverAll()
        {
            for (var i = 0; i < _guests.Length; i++) while (_guests[i].ToHost.Count > 0) DeliverToHost(i);
            SendNumbers();
            for (var i = 0; i < _guests.Length; i++) while (_guests[i].FromHost.Count > 0) DeliverToGuest(i);
        }

        private void DeliverToHost(int i)
        {
            if (_guests[i].ToHost.TryDequeue(out var change) && _host.FromPlayer(i + 1, change) is { } write) _hostShown[write.Key] = write.Value;
        }

        private void DeliverToGuest(int i)
        {
            var guest = _guests[i];
            if (guest.FromHost.TryDequeue(out var message))
                Write(guest.Shown, guest.Numbers.FromHost(message.Era, message.Done, message.Values, message.All));
        }

        // Like WorldSync.SendNumbers
        private void SendNumbers()
        {
            var changed = _host.TakeChanged();
            var all = !_sentAll;
            _sentAll = true;
            if (all) changed = _host.All.Select(x => (x.Key, x.Value)).ToList();
            for (var i = 0; i < _guests.Length; i++)
            {
                var done = _host.DoneFor(i + 1);
                if (changed.Count == 0 && done == _guests[i].Told && !all) continue;
                _guests[i].Told = done;
                _guests[i].FromHost.Enqueue((_host.Era, done, changed.ToList(), all));
            }
        }

        private static void Write(Dictionary<NumberKey, int> shown, List<(NumberKey Key, int Value)> numbers)
        {
            foreach (var (key, value) in numbers) shown[key] = value;
        }
    }
}
