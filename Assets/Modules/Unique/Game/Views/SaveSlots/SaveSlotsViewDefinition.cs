using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.UISystem;

namespace Vesolovsky.Game.Views
{
    public class SaveSlotsViewDefinition : IViewDefinition
    {
        public ViewName Name { get; set; } = ViewName.SaveSlots;
        public string Address { get; set; } = "SaveSlotsView";
        public string Id { get; set; } = "SaveSlotsView";
        public IViewInitData ViewInitData { get; set; } = ViewInitDataDefaults.Default;
        public IViewModelInitData ViewModelInitData { get; set; } = ViewModelInitDataDefaults.Default;
    }
}
