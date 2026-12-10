using CDRipper.Models;
using CDRipper.Services;

var failures=new List<string>();
void Test(string name,Action action){try{action();Console.WriteLine($"PASS {name}");}catch(Exception ex){failures.Add($"FAIL {name}: {ex.Message}");Console.Error.WriteLine(failures[^1]);}}
void Equal<T>(T expected,T actual){if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new Exception($"Expected '{expected}', got '{actual}'.");}
Test("official metadata wins and AI fills blanks",()=>{var official=new AlbumMetadata{Artist="Official Artist",Album="",Label="Official Label",Tracks=new([new TrackMetadata{Number=1,Title="Official One"}])};var ai=new AlbumMetadata{Artist="AI Artist",Album="AI Album",Label="AI Label",Tracks=new([new TrackMetadata{Number=1,Title="AI One"},new TrackMetadata{Number=2,Title="AI Two"}])};var result=MetadataMerger.Merge(official,ai,2);Equal("Official Artist",result.Artist);Equal("AI Album",result.Album);Equal("Official Label",result.Label);Equal("Official One",result.Tracks[0].Title);Equal("AI Two",result.Tracks[1].Title);});
Test("unsafe path characters are replaced",()=>{var value=PathSafety.Segment("  Album: A/B?  ");if(value.Contains(':')||value.Contains('/')||value.Contains('?'))throw new Exception(value);});
Test("reserved Windows name is escaped",()=>Equal("_CON",PathSafety.Segment("CON")));
Test("fenced AI JSON is parsed",()=>{var value=AiResponseParser.Parse("""
```json
{"artist":"A","album":"B","tracks":[{"number":1,"title":"Song","artist":"A"}]}
```
""");Equal("A",value.Artist);Equal("Song",value.Tracks[0].Title);});
Test("MusicBrainz disc ID has expected URL-safe length",()=>{var tracks=new[]{new DiscTrack{Number=1,StartLba=0,EndLba=15000},new DiscTrack{Number=2,StartLba=15000,EndLba=30000}};var id=DiscIdService.Calculate(1,2,30000,tracks);Equal(28,id.Length);if(id.Contains('+')||id.Contains('/')||id.Contains('='))throw new Exception(id);});
if(failures.Count>0){Console.Error.WriteLine($"{failures.Count} self-test(s) failed.");return 1;}Console.WriteLine("All CD Ripper self-tests passed.");return 0;
