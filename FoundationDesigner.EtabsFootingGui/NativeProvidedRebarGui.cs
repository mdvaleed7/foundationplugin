using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using FoundationDesigner.ETABS;
namespace FoundationDesigner.EtabsFootingGui;
internal sealed partial class WorkflowWindow
{
    private NativeProvidedRebarReview.Request? providedRequest;
    private NativeProvidedRebarReview.Evidence? providedEvidence;
    private readonly TextBlock providedStatus=new(){TextWrapping=TextWrapping.Wrap};
    private readonly DataGrid providedGrid=new(){Height=225,CanUserAddRows=false,IsReadOnly=true,AutoGenerateColumns=true};
    private void AddNativeProvidedRebarTab(){
        var tab=Tab("8  Provided rebar evidence");Note(tab,"Read-only evidence check: only the verified uniform rectangular middle-insertion SAFE22.7 scope, A outer/B inner, Fe415/T16, four provided rebar objects and two design strips. Physical raft pedestals/variable depth, required reinforcement, individual actual bar centres and development, shear/punching/crack approval remain NOT CHECKED.");
        Button(tab,"Load reviewed provided-rebar request",()=>{providedRequest=null;providedEvidence=null;ClearProvided();var f=new OpenFileDialog{Filter="JSON (*.json)|*.json",CheckFileExists=true};if(f.ShowDialog(this)!=true)return;using var j=ReadProvided(f.FileName);providedRequest=j.RootElement.Deserialize<NativeProvidedRebarReview.Request>(MultiJson);providedStatus.Text="Reviewed request loaded; no native evidence checked.";});
        Button(tab,"Load exact native readback JSON",()=>{providedEvidence=null;ClearProvided();var f=new OpenFileDialog{Filter="JSON (*.json)|*.json",CheckFileExists=true};if(f.ShowDialog(this)!=true)return;using var j=ReadProvided(f.FileName);var elem=j.RootElement.TryGetProperty("evidence",out var nested)?nested:j.RootElement;providedEvidence=elem.Deserialize<NativeProvidedRebarReview.Evidence>(MultiJson);providedStatus.Text="Evidence loaded; verify exact reviewed request.";});
        Button(tab,"Verify provided bars and strip assignment (offline)",()=>{ClearProvided();var result=NativeProvidedRebarReview.Verify(providedRequest??throw new InvalidOperationException("Load reviewed request."),providedEvidence??throw new InvalidOperationException("Load exact native evidence."));providedGrid.ItemsSource=result.ProvidedBars;providedStatus.Text=result.Status+". "+result.Reason+" Actual required steel and full structural design NOT CHECKED.";});
        tab.Children.Add(providedStatus);tab.Children.Add(providedGrid);Button(tab,"Export controlled qualification scope (not project results)",()=>{var f=new SaveFileDialog{Filter="JSON report (*.json)|*.json",FileName="controlled-fixture-scope-NOT-PROJECT-DESIGN.json"};if(f.ShowDialog(this)==true){using var stream=new FileStream(f.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);JsonSerializer.Serialize(stream,FoundationQualificationScope.Report(),MultiJson);}});Note(tab,"Evidence can be captured using exact guarded read-only generator command; no SAFE model changes from this tab. Native design preference size and material are distinct from provided bar objects; both must match.");
    }
    private void ClearProvided(){providedGrid.ItemsSource=null;providedStatus.Text="NOT CHECKED. No verified current evidence.";}
    private static JsonDocument ReadProvided(string p){using var f=File.OpenRead(p);if(f.Length<=0||f.Length>8_000_000)throw new ArgumentException("Input size bound.");var d=JsonDocument.Parse(f);try{RejectPhysicalDuplicates(d.RootElement);return d;}catch{d.Dispose();throw;}}
}
