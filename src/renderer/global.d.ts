import type { GarminBridge, WindowControlsBridge } from '../preload/index'
declare global { interface Window { garmin: GarminBridge; garminWindow: WindowControlsBridge } }
