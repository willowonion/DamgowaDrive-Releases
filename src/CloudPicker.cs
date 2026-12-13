using System.Windows;
using System.Windows.Controls;

namespace Drive.Cloud;

public partial class CloudWindow
{
    // Share eligibility is determined by the server response, not by WPF's
    // inherited IsEnabled value. Work temporarily disables the entire form.
    sealed record ShareOption(string Name,bool Available);
    bool updatingChoices;
    void PresentShares(Account account,string[] names,HashSet<string> local)
    {
        draft=account;
        bool automatic=account.Lan!=null;
        int matched=names.Count(local.Contains);
        Found.Text=$"{account.Label}   ·   WebDAV {names.Length}개"+(automatic?$"   ·   SMB 일치 {matched}개":"");
        Choices.Children.Clear();
        foreach(string name in names)
        {
            var option=new ShareOption(name,!automatic||local.Contains(name));
            var box=new CheckBox
            {
                Tag=option,IsChecked=option.Available,IsEnabled=option.Available,
                Content=name+(option.Available?"":"   ·   WebDAV 전용"),ToolTip=name
            };
            box.Checked+=ChoiceChanged;
            box.Unchecked+=ChoiceChanged;
            Choices.Children.Add(box);
        }
        PickerScroll.ScrollToTop();
        ShowOnly(PickPage);
        UpdateSelection();
    }

    string[] SelectedFolders()=>Choices.Children.Cast<CheckBox>()
        .Where(box=>box.IsChecked==true && box.Tag is ShareOption {Available:true})
        .Select(box=>((ShareOption)box.Tag).Name).ToArray();

    void ChoiceChanged(object sender,RoutedEventArgs e)
    {
        if(!updatingChoices)UpdateSelection();
    }
    void UpdateSelection()
    {
        int count=SelectedFolders().Length;
        int total=Choices.Children.Cast<CheckBox>().Count(box=>box.Tag is ShareOption {Available:true});
        PickCount.Text=$"{total}개 중 {count}개 선택";
        SaveSelection.Content=count>0?$"선택한 폴더 {count}개 저장 및 연결":"폴더를 선택하세요";
        SaveSelection.IsEnabled=count>0;
        CheckNone.IsEnabled=count>0;
        CheckEvery.IsEnabled=count<total;
        Say(count==0?"연결할 폴더를 하나 이상 선택하세요.":
            draft?.Lan==null?"선택한 폴더를 WebDAV로 연결합니다.":
            "로컬에서는 SMB, 외부에서는 WebDAV로 연결합니다. 같은 이름의 폴더가 같은 위치인지 확인하세요.");
    }
    void SetChoices(bool select)
    {
        updatingChoices=true;
        try
        {
            foreach(CheckBox box in Choices.Children)
                box.IsChecked=select && box.Tag is ShareOption {Available:true};
        }
        finally {updatingChoices=false;UpdateSelection();}
    }
    void SelectAll(object sender,RoutedEventArgs e)=>SetChoices(true);
    void SelectNone(object sender,RoutedEventArgs e)=>SetChoices(false);

    void Save(object sender,RoutedEventArgs e)
    {
        if(operation!=null || draft==null)return;
        // Freeze exactly what the user selected before Work disables the picker.
        var account=draft with{Folders=SelectedFolders()};
        if(account.Folders.Length==0){UpdateSelection();return;}
        Work($"폴더 {account.Folders.Length}개를 저장하고 있어요…",async ct=>
        {
            if(account.Lan!=null)
            {
                foreach(var name in account.Folders)LanBinding.ValidateShare(name);
                account=account with{Lan=account.Lan with{Share=account.Folders[0]}};
            }
            store.Save([..store.Accounts,account]);
            Choose(account);
            Say($"폴더 {account.Folders.Length}개를 저장했습니다. NAS에 연결하고 있어요…");
            try{await connectRegistered(account,ct);}
            catch(Exception ex)
            {
                throw new CloudError("보관함은 저장됐습니다. "+UserMessage.For(ex)+" ‘연결’을 눌러 다시 시도하세요.");
            }
        });
    }
}
