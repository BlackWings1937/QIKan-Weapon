using TaleWorlds.Library;

namespace EasternAutocracy
{
    public class SkillCrosshairVM : ViewModel
    {
        private bool _isAxeCrosshairVisible;
        private bool _isLanceCrosshairVisible;
        private bool _isLanceIdleCrosshairVisible;

        [DataSourceProperty]
        public bool IsAxeCrosshairVisible
        {
            get => _isAxeCrosshairVisible;
            set
            {
                if (value != _isAxeCrosshairVisible)
                {
                    _isAxeCrosshairVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsAxeCrosshairVisible));
                }
            }
        }

        [DataSourceProperty]
        public bool IsLanceCrosshairVisible
        {
            get => _isLanceCrosshairVisible;
            set
            {
                if (value != _isLanceCrosshairVisible)
                {
                    _isLanceCrosshairVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsLanceCrosshairVisible));
                }
            }
        }

        [DataSourceProperty]
        public bool IsLanceIdleCrosshairVisible
        {
            get => _isLanceIdleCrosshairVisible;
            set
            {
                if (value != _isLanceIdleCrosshairVisible)
                {
                    _isLanceIdleCrosshairVisible = value;
                    OnPropertyChangedWithValue(value, nameof(IsLanceIdleCrosshairVisible));
                }
            }
        }
    }
}
