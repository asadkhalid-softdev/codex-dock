using System;

namespace CodexDock
{
    internal static class HandoffActivityPresentation
    {
        public static string Blocker(BrokerStatus status,string owner)
        {
            if(status==null || !status.NativeTracking) return null;
            NativeKernelActivity activity;
            if(status.NativeActivity==null || owner==null || !status.NativeActivity.TryGetValue(owner,out activity) || activity==null || !activity.Verified || activity.Work==null)
                return "Account process activity could not be verified. Ownership stays with the current account.";
            var count=activity.Work.Length;
            if(count==0) return null; // No display blocker; this is not authorization.
            return count==1 ? "One account process still needs verification before handoff." : count+" account processes still need verification before handoff.";
        }
    }
}
