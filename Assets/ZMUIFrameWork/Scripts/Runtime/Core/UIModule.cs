using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// UI 窗口管理器
///1从 Resources 加载窗口预制体。
///2把预制体和对应的窗口脚本对象关联起来。
///3管理窗口的显示、隐藏、销毁。
///4记录当前有哪些窗口，以及哪些窗口正在显示。
///5控制“单遮罩”模式下由哪个窗口显示遮罩。
///6按先进先出顺序依次弹出排队的窗口。
/// </summary>
public class UIModule
{
    //私有静态单例
    private static UIModule _instance;
    //公开静态属性，其他代码通过 UIModule.Instance 访问管理器
    public static UIModule Instance { get { if (_instance == null) { _instance = new UIModule(); } return _instance; } }

    private Camera mUICamera;           //UI 专用相机。新窗口的 Canvas.worldCamera 会指向它
    private Transform mUIRoot;          //UI 窗口的父节点。加载出来的窗口会挂在这个节点下
    private WindowConfig mWindowConfig;//窗口配置资源。用窗口类名查出预制体在 Resources 下的加载路径。

    //所有窗口的名字到对象的映射
    private Dictionary<string, WindowBase> mAllWindowDic = new Dictionary<string, WindowBase>();
    //所有已加载、未销毁的窗口，包括隐藏窗口
    private List<WindowBase> mAllWindowList = new List<WindowBase>();
    //保存当前可见的窗口，用于查询当前窗口和处理遮罩 
    private List<WindowBase> mVisibleWindowList = new List<WindowBase>();

    private Queue<WindowBase> mWindowStack=new Queue<WindowBase>();// 队列， 用来管理弹窗的循环弹出
    private bool mStartPopStackWndStatus = false;//开始弹出堆栈的表只，可以用来处理多种情况，比如：正在出栈种有其他界面弹出，可以直接放到栈内进行弹出 等
    
    /// <summary>
    /// 初始化 UI 管理器依赖的场景对象和配置
    /// </summary>
    public void Initialize()
    {
        //获得场景对象
        mUICamera = GameObject.Find("UICamera").GetComponent<Camera>();
        mUIRoot = GameObject.Find("UIRoot").transform;
        mWindowConfig= Resources.Load<WindowConfig>("WindowConfig");
        //在手机上不会触发调用
#if UNITY_EDITOR
        mWindowConfig.GeneratorWindowConfig();
#endif
    }
    #region 窗口管理

    /// <summary>
    /// 只加载物体，不调用生命周期
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public void PreLoadWindow<T>() where T : WindowBase, new()
    {
        System.Type type = typeof(T);
        string wndName = type.Name;
        T windowBase = new T();
        //克隆界面，初始化界面信息
        //1.生成对应的窗口预制体
        GameObject nWnd = TempLoadWindow(wndName);
        //2.初始出对应管理类
        if (nWnd != null)
        {
            windowBase.gameObject = nWnd;
            windowBase.transform = nWnd.transform;
            windowBase.Canvas = nWnd.GetComponent<Canvas>();
            windowBase.Canvas.worldCamera = mUICamera;
            windowBase.Name = nWnd.name;
            windowBase.OnAwake();
            windowBase.SetVisible(false);
            //调整 RectTransform 锚点和偏移，让窗口铺满父节点
            RectTransform rectTrans = nWnd.GetComponent<RectTransform>();
            rectTrans.anchorMax = Vector2.one;
            rectTrans.offsetMax = Vector2.zero;
            rectTrans.offsetMin = Vector2.zero;
            //加入全部窗口字典和列表
            mAllWindowDic.Add(wndName, windowBase);
            mAllWindowList.Add(windowBase);
        }
        Debug.LogError("预加载窗口 窗口名字：" + wndName);
    }
    /// <summary>
    /// 弹出一个弹窗
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    public T PopUpWindow<T>() where T : WindowBase, new()
    {
        System.Type type = typeof(T);
        string wndName = type.Name;
        WindowBase wnd = GetWindow(wndName);
        
        //如果字典已经有这个窗口，就调用ShowWindow()让已加载对象显示
        if (wnd != null)
        {
            return ShowWindow(wndName) as T;
        }
        //否则new对象
        T t = new T();
        return InitializeWindow(t, wndName) as T;
    }
    /// <summary>
    /// 私有 PopUpWindow，这是队列系统内部使用的版本。
    /// 传入的是一个 WindowBase 对象，而不是通过泛型类型创建对象
    /// </summary>
    /// <param name="window"></param>
    /// <returns></returns>
    private WindowBase PopUpWindow(WindowBase window)
    {
        System.Type type = window.GetType();
        string wndName = type.Name;
        WindowBase wnd = GetWindow(wndName);
        if (wnd != null)
        {
            return ShowWindow(wndName) ;
        }
        return InitializeWindow(window, wndName) ;
    }
    
    /// <summary>
    /// 私有加载并首次显示一个窗口
    /// </summary>
    /// <param name="windowBase"></param>
    /// <param name="wndName"></param>
    /// <returns></returns>
    private WindowBase InitializeWindow(WindowBase windowBase, string wndName)
    {
        //1.生成对应的窗口预制体
        GameObject nWnd = TempLoadWindow(wndName);
        //2.初始出对应管理类
        if (nWnd != null)
        {
            windowBase.gameObject = nWnd;
            windowBase.transform = nWnd.transform;
            windowBase.Canvas = nWnd.GetComponent<Canvas>();
            windowBase.Canvas.worldCamera = mUICamera;
            windowBase.transform.SetAsLastSibling();
            windowBase.Name = nWnd.name;
            windowBase.OnAwake();
            windowBase.SetVisible(true);
            windowBase.OnShow();
            RectTransform rectTrans = nWnd.GetComponent<RectTransform>();
            rectTrans.anchorMax = Vector2.one;
            rectTrans.offsetMax = Vector2.zero;
            rectTrans.offsetMin = Vector2.zero;
            mAllWindowDic.Add(wndName, windowBase);
            mAllWindowList.Add(windowBase);
            mVisibleWindowList.Add(windowBase);
            SetWidnowMaskVisible();
            return windowBase;
        }
        Debug.LogError("没有加载到对应的窗口 窗口名字：" + wndName);
        return null;
    }
    
    /// <summary>
    /// 从 mAllWindowDic 找到窗口并显示它
    /// </summary>
    /// <param name="winName"></param>
    /// <returns></returns>
    private WindowBase ShowWindow(string winName)
    {
        WindowBase window = null;
        if (mAllWindowDic.ContainsKey(winName))
        {
            window = mAllWindowDic[winName];
            if (window.gameObject != null && window.Visible == false)
            {
                mVisibleWindowList.Add(window);//加入可见列表
                window.transform.SetAsLastSibling();//把 Transform 放到同级末尾
                window.SetVisible(true);
                SetWidnowMaskVisible();//重新计算遮罩
                window.OnShow();

            }
            return window;
        }
        else
            Debug.LogError(winName + " 窗口不存在，请调用PopUpWindow 进行弹出");
        return null;
    }
    
    /// <summary>
    /// 私有查找方法：按名字从 mAllWindowDic 查找窗口，找到就返回，找不到返回 null。它不会要求窗口可见。
    /// </summary>
    /// <param name="winName"></param>
    /// <returns></returns>
    private WindowBase GetWindow(string winName)
    {
        if (mAllWindowDic.ContainsKey(winName))
        {
            return mAllWindowDic[winName];
        }
        return null;
    }

    /// <summary>
    /// 获取已经弹出的弹窗
    /// 已经加载但是隐藏的窗口不会被它返回
    /// 找不到时会记录错误并返回null
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    public T GetWindow<T>() where T : WindowBase
    {
        System.Type type = typeof(T);
        //注意它查的是 mVisibleWindowList
        foreach (var item in mVisibleWindowList)
        {
            if (item.Name == type.Name)
            {
                return (T)item;
            }
        }
        Debug.LogError("该窗口没有获取到：" + type.Name);
        return null;
    }
    
    /// <summary>
    /// 隐藏窗口，最终会调用私有HideWindow
    /// </summary>
    /// <param name="wndName"></param>
    public void HideWindow(string wndName)
    {
        WindowBase window = GetWindow(wndName);
        HideWindow(window);
    }
    public void HideWindow<T>() where T : WindowBase
    {
        HideWindow(typeof(T).Name);
    }
    /// <summary>
    /// 私有隐藏窗口
    /// </summary>
    /// <param name="window"></param>
    private void HideWindow(WindowBase window)
    {
        //从可见窗口列表删除
        if (window != null && window.Visible)
        {
            mVisibleWindowList.Remove(window);
            window.SetVisible(false);//隐藏弹窗物体
            SetWidnowMaskVisible();//更新遮罩
            window.OnHide();
        }
        //在出栈的情况下，上一个界面隐藏时，自动打开栈中的下一个界面
        PopNextStackWindow(window);
    }

    private void DestroyWindow(string wndName)
    {
        WindowBase window = GetWindow(wndName);
        DestoryWindow(window);
    }
    ///泛型版本是公开入口。
    ///公开方法把 T 的类型名交给字符串版本，再找到窗口交给 私有DestoryWindow()。
    public void DestroyWinodw<T>() where T : WindowBase
    {
        DestroyWindow(typeof(T).Name);
    }
    
    /// <summary>
    /// 私有移除窗口
    /// </summary>
    /// <param name="window"></param>
    private void DestoryWindow(WindowBase window)
    {
        if (window != null)
        {
            //从字典、全部窗口列表、可见列表移除
            if (mAllWindowDic.ContainsKey(window.Name))
            {
                mAllWindowDic.Remove(window.Name);
                mAllWindowList.Remove(window);
                mVisibleWindowList.Remove(window);
            }
            window.SetVisible(false);//隐藏窗口
            SetWidnowMaskVisible();//更新遮罩
            window.OnHide();
            window.OnDestroy();
            GameObject.Destroy(window.gameObject);
            //在出栈的情况下，上一个界面销毁时，自动打开栈种的下一个界面
            PopNextStackWindow(window);
        }
    }
    
    /// <summary>
    /// 遍历全部窗口并销毁，参数 filterlist 用来指定保留的窗口名字
    /// </summary>
    /// <param name="filterlist"></param>
    public void DestroyAllWindow(List<string> filterlist = null)
    {
        //反向遍历列表：因为销毁过程中会从列表删除元素，倒着遍历更不容易漏项
        for (int i = mAllWindowList.Count - 1; i >= 0; i--)
        {
            WindowBase window = mAllWindowList[i];
            //名字在 filterlist 中：跳过，不销毁
            if (window == null || (filterlist != null && filterlist.Contains(window.Name)))
            {
                continue;
            }
            
            DestroyWindow(window.Name);
        }
        Resources.UnloadUnusedAssets();
    }

    /// <summary>
    /// 负责单遮罩模式：可见窗口中只让绘制层级最高的窗口显示遮罩
    /// </summary>
    private void SetWidnowMaskVisible()
    {
        if (!UISetting.Instance.SINGMASK_SYSTEM)
        {
            return;
        }
        WindowBase maxOrderWndBase = null;//最大渲染层级的窗口
        int maxOrder = 0;//最大渲染层级
        int maxIndex = 0;//最大排序下标 在相同父节点下的位置下标
        
        //1.关闭所有窗口的Mask 设置为不可见
        //2.从所有可见窗口中找到一个层级最大的窗口，把Mask设置为可见
        for (int i = 0; i < mVisibleWindowList.Count; i++)
        {
            WindowBase window = mVisibleWindowList[i];
            if (window != null && window.gameObject != null)
            {
                window.SetMaskVisible(false);
                if (maxOrderWndBase == null)
                {
                    maxOrderWndBase = window;
                    maxOrder = window.Canvas.sortingOrder;
                    maxIndex = window.transform.GetSiblingIndex();
                }
                else
                {
                    //找到最大渲染层级的窗口，拿到它
                    if (maxOrder < window.Canvas.sortingOrder)
                    {
                        maxOrderWndBase = window;
                        maxOrder = window.Canvas.sortingOrder;
                    }
                    //如果两个窗口的渲染层级相同，就找到同节点下最靠下一个物体，优先渲染Mask
                    else if (maxOrder == window.Canvas.sortingOrder && maxIndex < window.transform.GetSiblingIndex())
                    {
                        maxOrderWndBase = window;
                        maxIndex = window.transform.GetSiblingIndex();
                    }
                }
            }
        }
        if (maxOrderWndBase != null)
        {
            maxOrderWndBase.SetMaskVisible(true);
        }
    }
    /// <summary>
    /// 通过窗口名字加载并实例化UI预制体
    /// </summary>
    /// <param name="wndName"></param>
    /// <returns></returns>
    public GameObject TempLoadWindow(string wndName)
    {
        GameObject window = GameObject.Instantiate<GameObject>
            (Resources.Load<GameObject>(mWindowConfig.GetWindowPath(wndName)), mUIRoot);// 查询预制体路径。
        //window.transform.SetParent(mUIRoot);
        //设定局部缩放为单位缩放、局部位置为零、旋转为单位旋转
        window.transform.localScale = Vector3.one;
        window.transform.localPosition = Vector3.zero;
        window.transform.rotation = Quaternion.identity;
        //把新物体名字设成窗口名并返回
        window.name = wndName;
        return window;
    }
    #endregion
    #region 堆栈系统

    /// <summary>
    /// 把一个窗口请求加入队列
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="popCallBack"></param>
    public void PushWindowToStack<T>(Action<WindowBase> popCallBack=null) where T : WindowBase, new()
    {
        //创建一个 T 类型的窗口管理对象
        T wndBase = new T();
        //把可选回调保存到 PopStackListener
        wndBase.PopStackListener = popCallBack;
        mWindowStack.Enqueue(wndBase);
    }
    /// <summary>
    /// 弹出队列中第一个弹窗
    /// </summary>
    public void StartPopFirstStackWindow()
    {
        //如果流程已开始，直接返回，避免重复启动
        if (mStartPopStackWndStatus) return;
        mStartPopStackWndStatus = true;//已经开始进行堆栈弹出的流程，
        PopStackWindow();
    }
    /// <summary>
    /// 压入并且弹出堆栈弹窗
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="popCallBack"></param>
    public void PushAndPopStackWindow<T>(Action<WindowBase> popCallBack = null) where T : WindowBase, new()
    {
        //入队
        PushWindowToStack<T>(popCallBack);
        //出队
        StartPopFirstStackWindow();
    }
    /// <summary>
    /// 弹出堆栈中的下一个窗口
    /// </summary>
    /// <param name="windowBase"></param>
    private void PopNextStackWindow(WindowBase windowBase)
    {
        if (windowBase != null&&mStartPopStackWndStatus&&windowBase.PopStack)
        {
            windowBase.PopStack = false;
            PopStackWindow();
        }
    }
    /// <summary>
    /// 从队列中弹出弹窗
    /// </summary>
    /// <returns></returns>
    public bool PopStackWindow()
    {
        //先判断队列不为空
        if (mWindowStack.Count>0)
        {
            //取出队首窗口
            WindowBase window = mWindowStack.Dequeue();
            //通过私有 PopUpWindow(window) 显示它
            WindowBase popWindow= PopUpWindow(window);
            popWindow.PopStackListener = window.PopStackListener;
            popWindow.PopStack = true;
            popWindow.PopStackListener?.Invoke(popWindow);
            popWindow.PopStackListener = null;
            return true;
        }
        else
        {
            mStartPopStackWndStatus = false;
            return false;
        }
    }
    //清空还没有显示的窗口的队列
    public void ClearStackWindows()
    {
        mWindowStack.Clear();
    }
    #endregion
}

