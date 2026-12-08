using System.ComponentModel;
using System.Windows.Media;

namespace UosAdb
{
    /// <summary>批量操作中的一台设备。状态变化实时通知界面。</summary>
    internal class BatchItem : INotifyPropertyChanged
    {
        public string Address { get; set; }

        private string _status = "待处理";
        public string Status
        {
            get { return _status; }
            set
            {
                if (_status == value) return;
                _status = value;
                Raise("Status");
            }
        }

        private string _detail = "";
        public string Detail
        {
            get { return _detail; }
            set
            {
                if (_detail == value) return;
                _detail = value;
                Raise("Detail");
            }
        }

        private Brush _statusBrush;
        public Brush StatusBrush
        {
            get { return _statusBrush; }
            set
            {
                if (ReferenceEquals(_statusBrush, value)) return;
                _statusBrush = value;
                Raise("StatusBrush");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }
}
