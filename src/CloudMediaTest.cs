using System.Windows.Threading;

namespace Drive.Cloud;

public partial class CloudPlayer
{
    // Windows runners do not always have an audio endpoint. Distinguish a
    // constructed player from a confirmed MediaOpened and from decoder failure.
    internal static string TestPlayback()
    {
        if(!Supports("가족 #1.MP4")||!Supports("track.wav")||Supports("list.asx")||
           Supports("video.mp4.lnk")||Clock(TimeSpan.FromSeconds(3723))!="01:02:03")
            throw new InvalidDataException("media format or clock");
        string file=Path.Combine(Path.GetTempPath(),"Damgowa-"+Guid.NewGuid().ToString("N")+".wav");
        using(var w=new BinaryWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write)))
        {
            w.Write("RIFF"u8);w.Write(32036);w.Write("WAVEfmt "u8);w.Write(16);
            w.Write((short)1);w.Write((short)1);w.Write(8000);w.Write(16000);
            w.Write((short)2);w.Write((short)16);w.Write("data"u8);w.Write(32000);w.Write(new byte[32000]);
        }
        string audio=TryClip(file,"WAV");
        string video=Path.Combine(Path.GetTempPath(),"담고와 #"+Guid.NewGuid().ToString("N")+".mp4");
        // Original two-second solid teal H.264 baseline test pattern, 64x48, no audio.
        File.WriteAllBytes(video,Convert.FromBase64String("AAAAIGZ0eXBpc29tAAACAGlzb21pc28yYXZjMW1wNDEAAANJbW9vdgAAAGxtdmhkAAAAAAAAAAAAAAAAAAAD6AAAB9AAAQAAAQAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAnR0cmFrAAAAXHRraGQAAAADAAAAAAAAAAAAAAABAAAAAAAAB9AAAAAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAABAAAAAAAAAAAAAAAAAABAAAAAAEAAAAAwAAAAAAAkZWR0cwAAABxlbHN0AAAAAAAAAAEAAAfQAAAAAAABAAAAAAHsbWRpYQAAACBtZGhkAAAAAAAAAAAAAAAAAAAoAAAAUABVxAAAAAAALWhkbHIAAAAAAAAAAHZpZGUAAAAAAAAAAAAAAABWaWRlb0hhbmRsZXIAAAABl21pbmYAAAAUdm1oZAAAAAEAAAAAAAAAAAAAACRkaW5mAAAAHGRyZWYAAAAAAAAAAQAAAAx1cmwgAAAAAQAAAVdzdGJsAAAAt3N0c2QAAAAAAAAAAQAAAKdhdmMxAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAEAAMABIAAAASAAAAAAAAAABFUxhdmM2MS4xOS4xMDEgbGlieDI2NAAAAAAAAAAAAAAAGP//AAAALWF2Y0MBQsAK/+EAFmdCwAraEewEQAAAAwBAAAADAoPEiagBAARozg/IAAAAEHBhc3AAAAABAAAAAQAAABRidHJ0AAAAAAAAAegAAAAAAAAAGHN0dHMAAAAAAAAAAQAAAAoAAAgAAAAAFHN0c3MAAAAAAAAAAQAAAAEAAAAcc3RzYwAAAAAAAAABAAAAAQAAAAoAAAABAAAAPHN0c3oAAAAAAAAAAAAAAAoAAAAgAAAACgAAAAoAAAAKAAAACgAAAAoAAAAKAAAACgAAAAoAAAAKAAAAFHN0Y28AAAAAAAAAAQAAA3kAAABhdWR0YQAAAFltZXRhAAAAAAAAACFoZGxyAAAAAAAAAABtZGlyYXBwbAAAAAAAAAAAAAAAACxpbHN0AAAAJKl0b28AAAAcZGF0YQAAAAEAAAAATGF2ZjYxLjcuMTAzAAAACGZyZWUAAACCbWRhdAAAABxliIQ6EYoAAhFxwABAMjgACDTJycnXXXXXXXXgAAAABkGaIBWhsAAAAAZBmkAWobAAAAAGQZpgFqGwAAAABkGagBahsAAAAAZBmqAWobAAAAAGQZrAFqGwAAAABkGa4BahsAAAAAZBmwAWobAAAAAGQZsgFqGw"));
        return audio+Environment.NewLine+TryClip(video,"MP4");
    }
    static string TryClip(string file,string format)
    {
        var player=new CloudPlayer(file);
        var loop=new DispatcherFrame();
        var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(14)};
        timeout.Tick+=(_,_)=>loop.Continue=false;
        string result=$"Player window ready, {format} decoder timeout";
        player.Media.MediaOpened+=(_,_)=>{result="opened";loop.Continue=false;};
        player.Media.MediaFailed+=(_,e)=>{result=$"Player window ready, {format} unavailable on runner: 0x{e.ErrorException?.HResult:X8} · {e.ErrorException?.Message}";loop.Continue=false;};
        try
        {
            timeout.Start();
            player.Show();
            player.UpdateLayout();
            if(player.Play.ActualWidth<80||player.Seek.ActualWidth<200||player.FileTitle.Text!=Path.GetFileName(file))
                throw new InvalidDataException("player layout");
            Dispatcher.PushFrame(loop);
            if(result=="opened")
            {
                if(!player.Play.IsEnabled||!player.Seek.IsEnabled)throw new InvalidDataException(format+" duration");
                player.Toggle();
                player.Seek.Value=.5;
                player.Toggle();
                if(player.paused)throw new InvalidDataException(format+" controls");
                if(format=="MP4"&&player.Media.NaturalVideoWidth!=64)
                    throw new InvalidDataException("MP4 geometry");
                result=$"PASS MediaOpened {format}, pause, seek, resume";
            }
            else if(!player.External.IsVisible)
            {
                throw new InvalidDataException(format+" did not show fallback");
            }
            return result;
        }
        finally
        {
            timeout.Stop();player.Close();
            try{File.Delete(file);}catch(IOException){}
        }
    }
}
