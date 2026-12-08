namespace MouseDock.Services.Detection;

internal static partial class VendorProtocol
{
    private static ReferenceBatteryProtocol.Reading MouseExpansionRapooOffice(MouseExpansionLink link)
    {
        ReferenceBatteryProtocol.Reading result=null;
        for(int sample=0;sample<2;sample++)
        {
            link.Delay(100);link.Delay(10);
            if(!link.Write(MouseExpansionPacket(link.Output,0xBA,0xA5,0xAA),300))
                return ReferenceBatteryProtocol.Reading.Failed("Rapoo Office query failed");
            link.Delay(100);link.Delay(10);
            long deadline=link.Now+1000;
            result=null;
            for(int n=0;n<250&&link.Now<deadline;n++)
            {
                var b=link.GetInput(0xBA,32);
                if(b is not {Length:>=3 and <=32})break;
                if(b[0]==2){link.Delay(2);continue;}
                if(b[0]==1&&b[2]<=100)result=MouseExpansionValue(b[2],"Rapoo Office control-input reported percent");
                break;
            }
            if(result==null)return ReferenceBatteryProtocol.Reading.Failed("Rapoo Office busy or invalid battery reply");
        }
        return result;
    }
}
