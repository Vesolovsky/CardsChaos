using Vesolovsky.Core.UISystem;
using Vesolovsky.Game.UISystem;

namespace Vesolovsky.Game.Views
{
    public class LetterArchiveViewDefinition : IViewDefinition
    {
        public ViewName Name { get; set; } = ViewName.LetterArchive;
        public string Address { get; set; } = "LetterArchiveView";
        public string Id { get; set; } = "LetterArchiveView";
        public IViewInitData ViewInitData { get; set; } = ViewInitDataDefaults.Default;
        public IViewModelInitData ViewModelInitData { get; set; } = ViewModelInitDataDefaults.Default;
    }
}
