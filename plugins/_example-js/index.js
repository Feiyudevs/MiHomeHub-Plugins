// 示例 JS 插件：一台保存在内存里的示例空调，不访问任何网络。
// 真实品牌插件照这个骨架，把状态读写换成品牌自己的协议（走 host.http）即可。

const DEVICE_ID = 'demo-001';
const state = {
  power: false,
  mode: 1,
  targetTemp: 26,
  fanLevel: 2,
  currentTemp: 27.5
};

module.exports = {
  didPrefix: 'example-js:',

  discover: function () {
    host.log('info', '示例 JS 插件 discover');
    return [
      {
        id: DEVICE_ID,
        name: '示例空调（JS）',
        model: 'DEMO-AC',
        category: 'ac',
        ip: '127.0.0.1',
        controllable: true
      }
    ];
  },

  read: function (deviceId) {
    if (deviceId !== DEVICE_ID) return null;
    return {
      online: true,
      power: state.power,
      mode: state.mode,
      targetTemp: state.targetTemp,
      fanLevel: state.fanLevel,
      currentTemp: state.currentTemp,
      raw: {
        power: state.power,
        mode: state.mode,
        targetTemp: state.targetTemp,
        fanLevel: state.fanLevel
      }
    };
  },

  write: function (deviceId, command) {
    if (deviceId !== DEVICE_ID) throw new Error('NotSupported: 未知设备 ' + deviceId);
    switch (command.kind) {
      case 'Power':
        state.power = command.value !== 0;
        break;
      case 'Mode':
        state.mode = Math.round(command.value);
        break;
      case 'TargetTemp':
        state.targetTemp = Math.max(16, Math.min(30, command.value));
        break;
      case 'FanLevel':
        state.fanLevel = Math.round(command.value);
        break;
      default:
        throw new Error('NotSupported: ' + command.kind);
    }
  }
};