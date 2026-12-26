internal sealed class EnrollmentRecord
{
    public int schema {get;set;}
    public int? appContainer {get;set;}
    public bool alreadyInJob {get;set;}
    public int parentPid {get;set;}
    public long parentStartedUtcTicks {get;set;}
    public int probePid {get;set;}
    public long probeStartedUtcTicks {get;set;}
    public int childPid {get;set;}
    public bool enrolled {get;set;}
    public string groupName {get;set;}
    public long? parentJobHandle {get;set;}
}

internal sealed class KeeperRecord
{
    public int schema {get;set;}
    public int holderPid {get;set;}
    public long holderStartedUtcTicks {get;set;}
    public long holderJobHandle {get;set;}
    public EnrollmentRecord enrollment {get;set;}
}
