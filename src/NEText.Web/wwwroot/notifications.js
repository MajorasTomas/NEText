const settingKey = 'netext-notifications';

export function status() {
    if (!('Notification' in window)) {
        return 'unsupported';
    }
    if (Notification.permission === 'denied') {
        return 'blocked';
    }
    if (Notification.permission === 'granted' && localStorage.getItem(settingKey) !== 'off') {
        return 'on';
    }
    return 'off';
}

export async function enable() {
    if (!('Notification' in window)) {
        return 'unsupported';
    }
    const permission = await Notification.requestPermission();
    if (permission === 'granted') {
        localStorage.setItem(settingKey, 'on');
    }
    return status();
}

export function disable() {
    localStorage.setItem(settingKey, 'off');
    return status();
}

export function shouldShow(conversationId) {
    if (status() !== 'on') {
        return false;
    }
    const viewingThisChat = document.visibilityState === 'visible'
        && document.hasFocus()
        && location.pathname.toLowerCase().endsWith('/chats/' + conversationId.toLowerCase());
    return !viewingThisChat;
}

export function show(app, conversationId, title, body, icon) {
    const notification = new Notification(title, { body, icon, tag: conversationId });
    notification.onclick = () => {
        window.focus();
        app.invokeMethodAsync('OpenConversation', conversationId);
        notification.close();
    };
}
