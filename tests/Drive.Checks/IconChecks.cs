using Drive.Core;

internal static class IconChecks
{
    public static void Run(Action<bool,string> check)
    {
        const string ours = @"C:\Users\테스트 사용자\Damgowa Drive\Assets\DamgowaDrive.ico";
        const string custom = @"C:\Other\mine.ico";
        void Verify(string label, IconChange expected, bool attach, object? value = null,
            object? marker = null, bool machine = false, char letter = 'Z') =>
            check(DriveIconPolicy.Decide(letter,attach,value,marker,machine) == expected, "Explorer " + label);
        Verify("claim unused Z", IconChange.Install, true);
        Verify("claim D", IconChange.Install, true, letter:'D');
        Verify("exclude C", IconChange.None, true, letter:'C');
        Verify("reject invalid letter", IconChange.None, true, letter:'[');
        Verify("keep HKLM icon", IconChange.PreserveCustom, true, machine:true);
        Verify("keep HKCU icon", IconChange.PreserveCustom, true, custom);
        Verify("keep non-string", IconChange.PreserveCustom, true, 1);
        Verify("keep empty user value", IconChange.PreserveCustom, true, "");
        Verify("same icon without ownership", IconChange.None, false, ours);
        Verify("idempotent refresh", IconChange.None, true, ours, ours);
        Verify("normal disconnect", IconChange.Remove, false, ours, ours);
        Verify("machine override while live", IconChange.Remove, true, ours, ours, true);
        Verify("changed by user", IconChange.ForgetMarker, false, custom, ours);
        Verify("interrupted write", IconChange.ForgetMarker, false, null, ours);
        Verify("no change on spare drive", IconChange.None, false);
    }
}
