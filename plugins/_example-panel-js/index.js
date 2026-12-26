// 示例 JS 插件：用 panel(deviceId) 给一台「示例油烟机」铺自定义面板。
// 标准品类面板表达不了的设备（油烟机 / 净水器 / 各类带专有档位的厨电）照这个写：
//   panel(deviceId) -> { title, items: [...] }  // 告诉宿主界面长什么样
//   read(deviceId)  -> { online, props: { ... } } // 告诉宿主每个控件当前值
//   write(deviceId, { kind: 'SetProp', key, value }) // 用户动控件时回调这里

const DEVICE_ID = 'hood-001';
const state = {
  power: true,
  fan: 2,
  light: false,
  temp: 46,
  delay: 0
};

module.exports = {
  didPrefix: 'example-panel-js:',

  discover: function () {
    return [
      {
        id: DEVICE_ID,
        name: '示例油烟机（自定义面板）',
        model: 'DEMO-HOOD',
        category: 'other',
        ip: '127.0.0.1',
        controllable: true
      }
    ];
  },

  // 自定义面板：items 就是控件数组，key 与 read().props / write SetProp 的 key 一一对应
  panel: function (deviceId) {
    if (deviceId !== DEVICE_ID) return null;
    return {
      title: '油烟机面板',
      items: [
        { key: 'power', label: '电源', type: 'bool', writable: true, group: '常用' },
        {
          key: 'fan', label: '风速', type: 'enum', writable: true, group: '常用',
          options: [
            { value: 0, label: '关' },
            { value: 1, label: '低' },
            { value: 2, label: '中' },
            { value: 3, label: '高' }
          ]
        },
        { key: 'light', label: '照明', type: 'bool', writable: true, group: '常用' },
        { key: 'temp', label: '机身温度', type: 'number', unit: '°C', group: '状态' },
        { key: 'delay', label: '延时关机', type: 'number', writable: true, min: 0, max: 10, step: 1, unit: '分钟', stepper: true, group: '设置' }
      ]
    };
  },

  read: function (deviceId) {
    if (deviceId !== DEVICE_ID) return null;
    return {
      online: true,
      raw: state,
      props: {
        power: state.power,
        fan: state.fan,
        light: state.light,
        temp: state.temp,
        delay: state.delay
      }
    };
  },

  write: function (deviceId, command) {
    if (deviceId !== DEVICE_ID) throw new Error('NotSupported: 未知设备 ' + deviceId);
    if (command.kind !== 'SetProp') throw new Error('NotSupported: ' + command.kind);
    switch (command.key) {
      // bool 控件写入时 value 是数字：1 = 开，0 = 关
      case 'power':
        state.power = command.value !== 0;
        break;
      case 'fan':
        state.fan = Math.max(0, Math.min(3, Math.round(command.value)));
        break;
      case 'light':
        state.light = command.value !== 0;
        break;
      case 'delay':
        state.delay = Math.max(0, Math.min(10, Math.round(command.value)));
        break;
      default:
        throw new Error('NotSupported: ' + command.key);
    }
  }
};