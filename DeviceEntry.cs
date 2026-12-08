using System.ComponentModel;

namespace UosAdb
{
    /// <summary>一台已连接设备。Model 异步补全后自动通知界面。</summary>
    internal class DeviceEntry : INotifyPropertyChanged
    {
        public string Serial { get; set; }
        public string State { get; set; }

        private string _model;
        public string Model
        {
            get { return _model; }
            set
            {
                if (_model == value) return;
                _model = value;
                Raise("Model");
                Raise("Label");
            }
        }

        /// <summary>胶囊/列表上显示的主标题。</summary>
        public string Label
        {
            get { return string.IsNullOrWhiteSpace(_model) ? Serial : _model.Trim(); }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        public override string ToString()
        {
            return Label;
        }
    }
}
