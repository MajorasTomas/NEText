export function scrollToMessage(messageId) {
    const element = document.getElementById('message-' + messageId);
    if (element) {
        element.scrollIntoView({ block: 'center', behavior: 'smooth' });
    }
}
