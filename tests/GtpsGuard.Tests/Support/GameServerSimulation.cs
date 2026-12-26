using System.Buffers.Binary;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Net;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Support;

// server enet tiruan: jumlah slot terbatas, connect yang gak dijawab megang slot 31,5 detik
internal sealed class GameServerSimulation
{
    private const double GiveUpAfter = 31.5;
    private const double OneWay = 0.05;
    private const double TimeToAnswer = 0.02;

    private static readonly double[] ResendTimes = [0, 0.5, 1.5, 3.5, 7.5, 15.5];

    private readonly FakeTimeProvider _time = new();
    private readonly PriorityQueue<Action, double> _events = new();
    private readonly Dictionary<FlowKey, bool> _slots = [];
    private readonly HashSet<FlowKey> _waitingForAnswer = [];
    private readonly HashSet<FlowKey> _gone = [];
    private readonly byte[] _connect = Packets.Udp("10.0.0.1", 1, EnetPackets.Connect());
    private readonly byte[] _data = Packets.Udp("10.0.0.1", 1, EnetPackets.Data());
    private readonly bool _isProtected;
    private readonly int _slotCount;
    private double _now = 1;
    private double _stalledUntil;

    public GameServerSimulation(int slots, bool isProtected = true)
    {
        _slotCount = slots;
        _isProtected = isProtected;
        Flows = new FlowTable(_time);
        Filter = new UdpFilter(Flows, _time)
        {
            Rules = FilterRules.From(
                new GuardConfig { Game = new GameConfig { Slots = slots } }, AddressSet.Empty, AddressSet.Empty)
        };
        Flows.StartWatching(Ticks);
        Every(1, () => Flows.Sweep(Ticks));
    }

    public FlowTable Flows { get; }

    public UdpFilter Filter { get; }

    public int Arrived { get; private set; }

    public int Connected { get; private set; }

    public int DroppedFromPlayers { get; private set; }

    public int SlotsInUse => _slots.Count;

    private long Ticks => (long)(_now * _time.TimestampFrequency);

    public static FlowKey Sender(int number, ushort port = 5000) =>
        new(new ClientAddress(((UInt128)0xFFFF << 32) | (uint)(0x0B000000 + number * 7)), port, Packets.GamePort);

    public void Run(double seconds)
    {
        var end = _now + seconds;
        while (_events.TryPeek(out _, out var at) && at <= end)
        {
            var next = _events.Dequeue();
            _now = at;
            next();
        }

        _now = end;
    }

    public void PlayerArrives(FlowKey player, double after = 0) => At(_now + after, () =>
    {
        Arrived++;
        _waitingForAnswer.Add(player);
        foreach (var resend in ResendTimes)
        {
            At(_now + resend, () =>
            {
                if (_waitingForAnswer.Contains(player))
                    SendConnect(player);
            });
        }

        At(_now + GiveUpAfter, () => _waitingForAnswer.Remove(player));
    });

    public void Attack(
        double perSecond, double seconds, Func<int, FlowKey> pickSender, bool isGarbage = false, double after = 0)
    {
        var sent = 0;
        void Send()
        {
            var sender = pickSender(sent++);
            if (isGarbage)
                Passes(_connect, sender);
            else
                SendConnect(sender);

            if (sent < perSecond * seconds)
                At(_now + 1 / perSecond, Send);
        }

        At(_now + after, Send);
    }

    // alamat palsu yang niru jadwal kirim ulang enet
    public void Imitate(FlowKey sender, double after = 0)
    {
        foreach (var resend in ResendTimes)
            At(_now + after + resend, () => SendConnect(sender));
    }

    public void PlayerLeaves(FlowKey player)
    {
        _slots.Remove(player);
        _gone.Add(player);
    }

    // misalnya server lagi nyimpan data
    public void Stall(double seconds, double after = 0) => At(_now + after, () => _stalledUntil = _now + seconds);

    private void SendConnect(FlowKey sender)
    {
        if (Passes(_connect, sender))
            At(Math.Max(_now + TimeToAnswer, _stalledUntil), () => AcceptConnect(sender));
    }

    private void AcceptConnect(FlowKey sender)
    {
        // connectID sama = enet anggap kiriman ulang
        if (_slots.ContainsKey(sender) || _slots.Count >= _slotCount)
            return;

        _slots[sender] = false;
        foreach (var resend in ResendTimes)
        {
            At(_now + resend, () =>
            {
                if (_slots.TryGetValue(sender, out var isConnected) && !isConnected)
                    Reply(sender);
            });
        }

        At(_now + GiveUpAfter, () =>
        {
            if (_slots.TryGetValue(sender, out var isConnected) && !isConnected)
                _slots.Remove(sender);
        });
    }

    private void Reply(FlowKey receiver)
    {
        if (_now < _stalledUntil)
        {
            At(_stalledUntil, () => Reply(receiver));
            return;
        }

        Flows.NoteReply(receiver, Ticks);
        if (_waitingForAnswer.Contains(receiver))
            At(_now + 2 * OneWay, () => SendData(receiver));
    }

    private void SendData(FlowKey player)
    {
        if (!Passes(_data, player))
        {
            DroppedFromPlayers++;
            return;
        }

        if (!_waitingForAnswer.Remove(player))
            return;

        _slots[player] = true;
        Connected++;
        Every(0.5, () =>
        {
            if (_now >= _stalledUntil && !_gone.Contains(player))
                Flows.NoteReply(player, Ticks);
        });
        Every(0.1, () =>
        {
            if (!_gone.Contains(player))
                SendData(player);
        });
    }

    private bool Passes(byte[] packet, FlowKey sender)
    {
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12), (uint)sender.Address.Value);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(20), sender.PlayerPort);
        return !Filter.Decide(packet, Ticks, _isProtected).IsDropped() || !_isProtected;
    }

    private void Every(double seconds, Action action) => At(_now + seconds, () =>
    {
        action();
        Every(seconds, action);
    });

    private void At(double time, Action action) => _events.Enqueue(action, time);
}
