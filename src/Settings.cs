using System;
using BepInEx.Configuration;

namespace PlayroomsCoop;

internal sealed class Settings
{
    private readonly ConfigEntry<NetMode> _mode;
    private readonly ConfigEntry<string> _address;
    private readonly ConfigEntry<int> _port;
    private readonly ConfigEntry<string> _password;
    private readonly ConfigEntry<string> _name;
    private readonly ConfigEntry<string> _model;
    private readonly ConfigEntry<string> _id;
    private readonly ConfigEntry<bool> _monsterNames;
    private readonly ConfigEntry<bool> _showActions;
    private readonly ConfigEntry<bool> _blinding;
    private readonly ConfigEntry<bool> _logGameEvents;

    public Settings(ConfigFile file)
    {
        _mode = file.Bind("Network", "Mode", NetMode.Off,
            "Rooms are made in Coop.exe in the game. This is for connecting without the relay: Host, Join, or Loopback (try it alone at every start)");
        _address = file.Bind("Network", "Address", "127.0.0.1", "Host's IP address, used by Join");
        _port = file.Bind("Network", "Port", 27777, "UDP port for Host and Join. The host has to forward it, or use a VPN such as Tailscale");
        _password = file.Bind("Network", "Password", "", "For Host and Join, the same for everyone. Sent unencrypted, so don't reuse a real one");
        _name = file.Bind("Player", "Name", "Player", "Name shown above your head. Can also be changed in the game: Shift+F8, then F7");
        _model = file.Bind("Player", "Model", "tachyon", "How others see you: a folder in the plugin's models folder. Can also be changed in the game: Shift+F8, then F6. Empty for a capsule");
        _id = file.Bind("Player", "Id", "", "Made up at the first start. A host's world keeps your statistics under it, even if you change your name");
        if (_id.Value.Length == 0) _id.Value = Guid.NewGuid().ToString("N");
        _monsterNames = file.Bind("Player", "MonsterNames", true, "Shows whose monster it is above the ones that hunt other players. Those can't hurt you");
        _showActions = file.Bind("Player", "ShowActions", false, "Also shows above the others' heads what they hold and do. For testing");
        _blinding = file.Bind("Player", "Blinding", true, "Your screen turns white when someone points a flashlight at your face");
        _logGameEvents = file.Bind("Debug", "LogGameEvents", false, "Writes balls, gifts, robots, enemies and statistics to LogOutput.log");
    }

    public NetMode Mode => _mode.Value;
    public string Address => _address.Value;
    public int Port => _port.Value;
    public string Password => _password.Value;

    public string PlayerName
    {
        get => _name.Value;
        set => _name.Value = value;
    }

    public string Model
    {
        get => _model.Value;
        set => _model.Value = value;
    }

    public string PlayerId => _id.Value;
    public bool MonsterNames => _monsterNames.Value;
    public bool ShowActions => _showActions.Value;
    public bool Blinding => _blinding.Value;
    public bool LogGameEvents => _logGameEvents.Value;
}
