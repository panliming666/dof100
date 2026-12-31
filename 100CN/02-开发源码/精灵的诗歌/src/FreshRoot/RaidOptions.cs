using System;
using System.IO;

namespace FreshRoot;

// Native C656 without a tail is retained for old local clients. For the CN100
// form, the roster, cost projection and first payment must agree on one price.
internal sealed record RaidOptions(byte Single,byte Hard,byte SubMode,byte Filter,RaidPath Path,long Ticket)
{
    internal static RaidOptions Parse(byte channel,byte raid,ReadOnlySpan<byte> data)
    {
        if (data.Length is not (4 or 5) || data.Length==5 && data[4]!=0 || data[3]>7)
            throw new InvalidDataException("Invalid raid options");
        var path=(channel,raid,data[0],data[1],data[2]) switch {
            (67,6,0,0,0)=>RaidPath.SiroccoNormal,
            (67,6,0,1,0)=>RaidPath.SiroccoHard,
            // The guide UI switches to the single-player channel before sending C656.
            // Option2 distinguishes guide from squad on that shared channel.
            (67 or 68,6,1,0,0)=>RaidPath.SiroccoGuide,
            (68,6,1,0,3)=>RaidPath.SiroccoSquad,
            (76,7,0,0,0)=>RaidPath.OzmaNormal,
            (76 or 78,7,1,0,0)=>RaidPath.OzmaGuide,
            (78,7,1,0,3)=>RaidPath.OzmaSquad,
            (50,3,0,0,0)=>RaidPath.PreyRaid,
            (50,3,1,0,0)=>RaidPath.PreyGuide,
            (45,2,0,0,0)=>RaidPath.FiendWarRaid,
            (45,2,1,0,0)=>RaidPath.FiendWarGuide,
            _=>throw new InvalidDataException("Unknown raid channel or mode")
        };
        return new(data[0],data[1],data[2],data[3],path,RaidAdmission.PriceFor(path));
    }
}
