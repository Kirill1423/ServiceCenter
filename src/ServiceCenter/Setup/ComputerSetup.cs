// SPDX-License-Identifier: GPL-3.0-only
namespace ServiceCenter;

internal enum ComputerRole { Primary, Secondary, Standalone }

// Keep the existing comparison flag as the source of truth for paired machines.
internal sealed record ComputerSetup(string Name,ComputerRole Role,string Language,ProjectionProfile Profile,
    string Device,bool Automatic,string[] Folders,bool CheckUpdates)
{
    internal static ComputerSetup From(AppState s)=>new(s.ComputerName,
        s.Standalone?ComputerRole.Standalone:s.ComparisonPrimary?ComputerRole.Primary:ComputerRole.Secondary,
        s.Language,s.ActiveProjection,s.OutputDevice,s.AutoSelectOutput,s.Roots.ToArray(),s.CheckUpdatesAtStartup);

    internal string RoleTitle=>Role switch
    {
        ComputerRole.Primary=>Language=="uk"?"Основний комп’ютер":"Основной компьютер",
        ComputerRole.Secondary=>Language=="uk"?"Другий комп’ютер":"Второй компьютер",
        _=>Language=="uk"?"Один комп’ютер":"Один компьютер"
    };

    internal static DisplayInfo? ResolveDisplay(AppState state,IEnumerable<DisplayInfo> screens)=>
        screens.FirstOrDefault(d=>!d.Primary&&(state.OutputDevice==""?state.AutoSelectOutput:d.Device==state.OutputDevice));

    internal void Apply(AppState state)
    {
        state.ComputerName=Name.Trim();
        state.Standalone=Role==ComputerRole.Standalone;
        state.ComparisonPrimary=Role!=ComputerRole.Secondary;
        state.Language=Language;
        state.OutputDevice=Device;
        state.AutoSelectOutput=Automatic;
        state.Roots=Folders.ToList();
        state.CheckUpdatesAtStartup=CheckUpdates;
        Profile.Activate(state);
    }

    internal void Save(AppState state,StateStore store)
    {
        var previous=From(state);
        try {Apply(state);store.Save(state);}
        catch {previous.Apply(state);throw;}
    }
}
