// TikTok Message Automation Script
// This script is injected into the TikTok WebView to automate messaging

(function () {
    var userName = '[UserName]';
    var message = '[Message]';
    var isGroup = '[IsGroup]' === 'true';
    // Read-only runs update flames and pictures; they never type or send.
    var readOnly = '[ReadOnly]' === 'true';
    var directModeRaw = '[DirectMode]';
    var directMode = (directModeRaw === 'true');
    var directPhase = '[DirectPhase]';
    var found = false;
    var chatIndex = 0;
    var chatItems = [];
    var maxScrollAttempts = 50;
    var scrollAttempts = 0;
    var checkedUsernames = {};
    var newItemsFound = 0;
    var chatsIdentified = 0;

    var log = function (msg) {
        if (typeof StreakApp == 'undefined') {
            console.log(msg);
            return;
        }
        StreakApp.log(msg);
    };

    // ── Environment & Diagnostics ────────────────────────────────────────────

    var dumpEnvironment = function () {
        log('=== FULL ENVIRONMENT DUMP ===');
        log('[ENV] User Agent: ' + navigator.userAgent);
        log('[ENV] Platform: ' + navigator.platform);
        log('[ENV] Page URL: ' + window.location.href);
        log('[ENV] Page Title: ' + document.title);
        log('[ENV] Document Ready: ' + document.readyState);
        log('[ENV] Total DOM elements: ' + document.querySelectorAll('*').length);
        log('[ENV] Viewport: ' + window.innerWidth + 'x' + window.innerHeight);
        log('[ENV] Screen: ' + screen.width + 'x' + screen.height);

        log('[DOM] <html>: ' + (document.documentElement ? 'YES' : 'NO'));
        log('[DOM] <body>: ' + (document.body ? 'YES' : 'NO'));
        log('[DOM] Elements with id: ' + document.querySelectorAll('[id]').length);
        log('[DOM] Elements with class: ' + document.querySelectorAll('[class]').length);
        log('[DOM] Elements with data-e2e: ' + document.querySelectorAll('[data-e2e]').length);

        // TikTok-specific structure checks
        log('[TIKTOK] #app: ' + (document.getElementById('app') ? 'YES' : 'NO'));
        log('[TIKTOK] [id*="app"]: ' + document.querySelectorAll('[id*="app"]').length);
        log('[TIKTOK] [class*="messages"]: ' + document.querySelectorAll('[class*="messages"]').length);
        log('[TIKTOK] [class*="Messages"]: ' + document.querySelectorAll('[class*="Messages"]').length);
        log('[TIKTOK] [class*="chat"]: ' + document.querySelectorAll('[class*="chat"]').length);
        log('[TIKTOK] [class*="Chat"]: ' + document.querySelectorAll('[class*="Chat"]').length);
        log('[TIKTOK] [class*="conversation"]: ' + document.querySelectorAll('[class*="conversation"]').length);
        log('[TIKTOK] [class*="Conversation"]: ' + document.querySelectorAll('[class*="Conversation"]').length);
        log('[TIKTOK] [contenteditable]: ' + document.querySelectorAll('[contenteditable]').length);

        // Framework detection
        log('[FRAMEWORK] window.React: ' + (typeof window.React !== 'undefined' ? 'YES' : 'NO'));
        log('[FRAMEWORK] __REACT_DEVTOOLS_GLOBAL_HOOK__: ' + (typeof window.__REACT_DEVTOOLS_GLOBAL_HOOK__ !== 'undefined' ? 'YES' : 'NO'));
        log('[FRAMEWORK] __NEXT_DATA__: ' + (typeof window.__NEXT_DATA__ !== 'undefined' ? 'YES' : 'NO'));

        log('=== END ENVIRONMENT DUMP ===');
    };

    var dumpDataE2eValues = function () {
        var allE2e = document.querySelectorAll('[data-e2e]');
        var uniqueVals = {};
        for (var i = 0; i < allE2e.length; i++) {
            var val = allE2e[i].getAttribute('data-e2e');
            if (val) uniqueVals[val] = true;
        }
        var keys = Object.keys(uniqueVals);
        log('[DATA-E2E] Total elements: ' + allE2e.length + ', Unique values: ' + keys.length);

        var chunk = [];
        for (var j = 0; j < keys.length; j++) {
            chunk.push(keys[j]);
            if (chunk.length >= 15 || j === keys.length - 1) {
                log('[DATA-E2E] ' + chunk.join(', '));
                chunk = [];
            }
        }
    };

    var searchUsernameInDom = function () {
        log('[USERNAME-SEARCH] Hunting for: ' + userName);
        var xpath = "//*[contains(text(), '" + userName + "')]";
        var result = document.evaluate(xpath, document, null, XPathResult.ANY_TYPE, null);
        var node = result.iterateNext();
        var foundNodes = 0;

        while (node && foundNodes < 5) {
            foundNodes++;
            var current = node;
            var path = [];
            var foundE2e = null;

            for (var k = 0; k < 8 && current && current !== document.body; k++) {
                path.unshift(current.tagName);
                if (current.hasAttribute && current.hasAttribute('data-e2e')) {
                    foundE2e = current.getAttribute('data-e2e');
                    break;
                }
                current = current.parentNode;
            }

            if (foundE2e) {
                log('[USERNAME-SEARCH] Found inside data-e2e="' + foundE2e + '" (tags: ' + path.join('>') + ')');
            } else {
                log('[USERNAME-SEARCH] Found text, no data-e2e parent. Tags: ' + path.join('>'));
            }

            node = result.iterateNext();
        }

        if (foundNodes === 0) {
            log('[USERNAME-SEARCH] CRITICAL: "' + userName + '" not found anywhere in DOM!');
        }
    };

    var dumpFullDiagnostics = function () {
        dumpEnvironment();
        log('=== PAGE DIAGNOSTICS START ===');
        dumpDataE2eValues();
        searchUsernameInDom();

        // Log visible body text length to detect empty/blocked pages
        var bodyText = (document.body && document.body.innerText) || '';
        log('[PAGE] Body text length: ' + bodyText.length + ' chars');
        if (bodyText.length < 200) {
            log('[PAGE] Body text (short page): ' + bodyText.substring(0, 200));
        }

        // Check for common TikTok error/block indicators
        var errorIndicators = ['captcha', 'verify', 'blocked', 'suspended', 'error', 'login'];
        for (var i = 0; i < errorIndicators.length; i++) {
            if (bodyText.toLowerCase().indexOf(errorIndicators[i]) !== -1) {
                log('[PAGE] WARNING: Body contains "' + errorIndicators[i] + '"');
            }
        }

        log('=== PAGE DIAGNOSTICS END ===');
    };

    // ── Chat Item Discovery ──────────────────────────────────────────────────

    var findChatItems = function () {
        // Primary: current TikTok DM rows. Match rows only: a broad *='conversation'
        // also matches the list, avatar, nickname and menu nodes inside each row.
        var items = document.querySelectorAll("[data-e2e='dm-new-conversation-item'], [data-e2e*='conversation-item']");
        if (items.length > 0) {
            log('[FIND] Found ' + items.length + ' items via: conversation selectors');
            return items;
        }

        // Fallback selectors — TikTok periodically renames data-e2e values.
        // Keep these specific. Broad class/role matches click the wrong row.
        var fallbacks = [
            "a[href*='/messages/']",
            "[data-e2e*='chat-list-item']",
            "[data-e2e*='chat-item']",
            "[class*='ConversationItem']",
            "[class*='conversation-item']"
        ];
        for (var i = 0; i < fallbacks.length; i++) {
            try {
                items = document.querySelectorAll(fallbacks[i]);
                if (items.length > 0) {
                    log('[FIND] Found ' + items.length + ' items via fallback: ' + fallbacks[i]);
                    return items;
                }
            } catch (e) { }
        }

        log('[FIND] WARNING: No chat items found with any selector');
        return [];
    };

    var findChatListContainer = function () {
        if (chatItems.length > 0) {
            var parent = chatItems[0].parentElement;
            while (parent && parent !== document.body) {
                if (parent.scrollHeight > parent.clientHeight + 10) {
                    return parent;
                }
                parent = parent.parentElement;
            }
        }
        var candidates = document.querySelectorAll('[class*="ChatList"], [class*="chatList"], [class*="conversation-list"]');
        for (var i = 0; i < candidates.length; i++) {
            if (candidates[i].scrollHeight > candidates[i].clientHeight + 10) {
                return candidates[i];
            }
        }
        return null;
    };

    // The service auto-disables friends on "User not found in chat list", so only
    // report that when at least one chat could actually be identified.
    var reportNotFound = function () {
        reportError(chatsIdentified > 0
            ? 'User not found in chat list'
            : 'Could not read any chat header (TikTok layout may have changed)');
    };

    // ── Scroll & Retry ───────────────────────────────────────────────────────

    var scrollAndRetry = function () {
        scrollAttempts++;
        if (scrollAttempts > maxScrollAttempts) {
            log('[SCROLL] Max scroll attempts reached (' + maxScrollAttempts + ')');
            reportNotFound();
            return;
        }
        var container = findChatListContainer();
        if (!container) {
            log('[SCROLL] No scrollable chat container found');
            reportNotFound();
            return;
        }
        var prevScrollTop = container.scrollTop;
        var prevCount = chatItems.length;
        // Scroll by one viewport height, not to the bottom — TikTok's virtualized
        // list recycles DOM nodes and jumping to scrollHeight skips conversations.
        container.scrollTop += container.clientHeight * 3;
        log('[SCROLL] Scrolling chat list (attempt ' + scrollAttempts + '/' + maxScrollAttempts + ', scrolling by ' + (container.clientHeight * 3) + 'px)...');
        setTimeout(function () {
            chatItems = findChatItems();
            log('[SCROLL] After scroll: ' + chatItems.length + ' items, scrollTop: ' + container.scrollTop + ' (was ' + prevScrollTop + ')');

            if (container.scrollTop <= prevScrollTop) {
                log('[SCROLL] Scroll did not move — end of list');
                reportNotFound();
                return;
            }

            // After scrolling, clicking items near the top scrolls the sidebar
            // back up, undoing our scroll. Only check items from the lower portion
            // of the list where new content from the scroll appears.
            // Use max(0, prevCount - 5) to catch a few overlapping items for safety.
            var startFrom = Math.max(0, prevCount - 15);
            newItemsFound = 0;
            log('[SCROLL] Scanning from item ' + (startFrom + 1) + '/' + chatItems.length + ' (known: ' + Object.keys(checkedUsernames).length + ' users)');
            chatIndex = startFrom;
            checkNextChat();
        }, 2000);
    };

    // ── Username Detection ───────────────────────────────────────────────────

    var findCurrentChatUniqueId = function () {
        var el = document.querySelector('[data-e2e="chat-uniqueid"]');
        return el ? (el.textContent || '').trim().replace(/^@/, '') : '';
    };

    // Only read the open chat's header. Profile links elsewhere on the page belong
    // to the logged-in user or to notifications, never reliably to the open chat.
    var findCurrentChatUsername = function () {
        var uniqueId = findCurrentChatUniqueId();
        if (uniqueId) return uniqueId;

        var chatHeader = document.querySelector('[data-e2e="chat-header"]') ||
            document.querySelector('[class*="ChatHeader"]') ||
            document.querySelector('[class*="chatHeader"]');
        var headerLink = chatHeader && chatHeader.querySelector('a[href*="/@"]');
        if (headerLink) {
            var match = (headerLink.getAttribute('href') || '').match(/\/@([^\/?]+)/);
            if (match) return match[1];
        }

        log('[HEADER] No username found in the chat header');
        return '';
    };

    var isTargetUser = function (currentName) {
        if (!currentName || !userName) return false;
        if (isGroup) {
            // Substring match for group names (may contain emoji/extra text)
            return currentName.toLowerCase().trim().indexOf(userName.toLowerCase().trim()) !== -1;
        }
        return currentName.toLowerCase().trim() === userName.toLowerCase().trim();
    };

    // Get the header text for group matching (no profile link needed)
    var findCurrentChatName = function () {
        var header = document.querySelector('[data-e2e="chat-header"]') ||
            document.querySelector('[class*="ChatHeader"]') ||
            document.querySelector('[class*="chatHeader"]') ||
            document.querySelector('[class*="DivChatHeader"]');
        var headerProfileLink = header && header.querySelector('a[href*="/@"]');
        var nickname = document.querySelector('[data-e2e="dm-new-chat-nickname"]');
        if (nickname) {
            // Treat as a DM whenever either chat-uniqueid or a header profile link is present.
            if (findCurrentChatUniqueId() || headerProfileLink) return '';
            return (nickname.textContent || '').trim();
        }

        if (!header) {
            log('[HEADER] No chat header found');
            return '';
        }

        var headerText = (header.textContent || '').trim();
        var profileLink = headerProfileLink;

        // Group-specific markers from detect_groups.js
        var hasGroupClass = !!header.querySelector('[class*="group"], [class*="Group"], [class*="member"], [class*="Member"]');
        var memberMatch = headerText.match(/(\d+)\s*member/i);
        var avatarContainerImgs = header.querySelectorAll('[data-e2e*="avatar"] img, [class*="Avatar"] img, [class*="avatar"] img');
        var avatars = avatarContainerImgs.length > 0 ? avatarContainerImgs : header.querySelectorAll('img');

        log('[HEADER] Detect: profileLink=' + !!profileLink + ', groupClass=' + hasGroupClass + ', memberMatch=' + !!memberMatch + ', avatars=' + avatars.length);

        if (profileLink && !hasGroupClass && !memberMatch) {
            log('[HEADER] Detected as DM (has profile link)');
            return '';
        }

        if (hasGroupClass || memberMatch || avatars.length > 1) {
            log('[HEADER] Detected as GROUP via markers: "' + headerText.substring(0, 30) + '"');
            return headerText;
        }

        // Conservative fallback: if there is NO profile link, we treat it as a potential group
        log('[HEADER] Treating as potential group (no profile link): "' + headerText.substring(0, 30) + '"');
        return headerText;
    };

    // ── Message Input & Sending ──────────────────────────────────────────────

    var findMessageInput = function () {
        var editor = document.querySelector('[data-e2e="message-input-area"] [contenteditable="true"]') ||
            document.querySelector('[class*="DraftEditor-editorContainer"] [contenteditable="true"]') ||
            document.querySelector('[class*="DraftEditor-root"] [contenteditable="true"]') ||
            document.querySelector('div[contenteditable="true"][role="textbox"]') ||
            document.querySelector('div[contenteditable="true"]');

        return editor;
    };

    var findDraftEditor = function (messageInput) {
        var key = Object.keys(messageInput).find(function (k) {
            return k.startsWith('__reactFiber$') || k.startsWith('__reactInternalInstance$');
        });

        if (!key) {
            log('[DRAFT] React fiber not found on input element');
            return null;
        }

        log('[DRAFT] Found React fiber key: ' + key.substring(0, 20) + '...');
        var fiber = messageInput[key];
        var current = fiber;
        var depth = 0;

        while (current) {
            depth++;
            if (current.stateNode && current.stateNode.editor) {
                log('[DRAFT] Found Draft.js editor at fiber depth ' + depth);
                return current.stateNode;
            }
            current = current.return;
        }

        log('[DRAFT] Draft editor instance not found (walked ' + depth + ' fiber nodes)');
        return null;
    };

    var typeMessage = function (messageInput, callback) {
        if (readOnly) return;
        log('[TYPE] Starting typeMessage...');

        var draftEditor = findDraftEditor(messageInput);

        if (draftEditor) {
            log('[TYPE] Using Draft.js _onPaste method');

            draftEditor.focus();

            setTimeout(function () {
                var dataTransfer = new DataTransfer();
                dataTransfer.setData('text/plain', message);

                var pasteEvent = new ClipboardEvent('paste', {
                    bubbles: true,
                    cancelable: true,
                    clipboardData: dataTransfer
                });

                try {
                    draftEditor._onPaste(pasteEvent);
                    log('[TYPE] _onPaste called successfully');
                } catch (e) {
                    log('[TYPE] _onPaste error: ' + e.message);
                }

                setTimeout(function () {
                    var content = messageInput.textContent || '';
                    log('[TYPE] Content after _onPaste: "' + content.substring(0, 50) + '" (len=' + content.length + ')');
                    callback();
                }, 300);
            }, 200);
        } else {
            log('[TYPE] Draft.js not found, falling back to execCommand');

            messageInput.click();
            messageInput.focus();

            setTimeout(function () {
                var selection = window.getSelection();
                var range = document.createRange();
                range.selectNodeContents(messageInput);
                range.collapse(false);
                selection.removeAllRanges();
                selection.addRange(range);

                document.execCommand('insertText', false, message);
                var content = messageInput.textContent || '';
                log('[TYPE] Content after execCommand: "' + content.substring(0, 50) + '" (len=' + content.length + ')');

                setTimeout(callback, 300);
            }, 200);
        }
    };

    var normalizeComposerText = function (value) {
        return (value || '').replace(/[\u200B-\u200D\uFEFF]/g, '').trim();
    };

    var findSendButton = function () {
        return document.querySelector('[data-e2e="dm-new-send-btn"]') ||
            document.querySelector('[data-e2e*="send-btn"]');
    };

    var isSendButtonDisabled = function (btn) {
        if (!btn) {
            return false;
        }
        return !!btn.disabled || (btn.getAttribute && btn.getAttribute('aria-disabled') === 'true');
    };

    var matchChatSendError = function (rawText) {
        var text = (rawText || '').toLowerCase();
        if (!text) {
            return '';
        }
        var privacyPhrases = [
            'you can only send messages to friends',
            'due to this user\'s privacy settings',
            'cannot send messages to this user',
            'cannot send more messages',
            'you can\'t send messages',
            'solo puedes enviar mensajes a amigos',
            'debido a la configuración de privacidad',
            'no puedes enviar mensajes',
            'vous ne pouvez envoyer des messages qu\'à vos amis',
            'en raison des paramètres de confidentialité',
            'vous ne pouvez pas envoyer de messages'
        ];
        var failedPhrases = [
            'couldn\'t send',
            'could not send',
            'failed to send',
            'message not sent',
            'no se pudo enviar',
            'error al enviar',
            'impossible d\'envoyer',
            'échec de l\'envoi'
        ];
        var i;
        for (i = 0; i < privacyPhrases.length; i++) {
            if (text.indexOf(privacyPhrases[i]) !== -1) {
                return 'Message blocked by TikTok privacy settings';
            }
        }
        for (i = 0; i < failedPhrases.length; i++) {
            if (text.indexOf(failedPhrases[i]) !== -1) {
                return 'Message failed to send on TikTok';
            }
        }
        return '';
    };

    var getChatAreaText = function () {
        var area = document.querySelector('[data-e2e="dm-new-message-list"], [data-e2e="message-list"], [data-e2e="chat-room"], main');
        if (area) {
            return area.innerText || area.textContent || '';
        }
        return (document.body && document.body.innerText) || '';
    };

    var countFailureIndicators = function () {
        return document.querySelectorAll('[data-e2e*="send-fail"], [data-e2e*="message-fail"], [data-e2e*="error-icon"], [class*="FailedIcon"], [class*="SendFail"]').length;
    };

    var sendMessage = function (messageInput) {
        var sendBtn = findSendButton();

        if (sendBtn) {
            if (isSendButtonDisabled(sendBtn)) {
                log('[SEND] Send button is disabled (aria-disabled=' + sendBtn.getAttribute('aria-disabled') + ')');
                return 'disabled';
            }
            log('[SEND] Found send button, clicking...');
            if (typeof sendBtn.click === 'function') {
                sendBtn.click();
            } else {
                sendBtn.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
            }
            return 'clicked';
        }

        log('[SEND] No send button found, pressing Enter...');
        messageInput.dispatchEvent(new KeyboardEvent('keydown', {
            key: 'Enter',
            code: 'Enter',
            keyCode: 13,
            which: 13,
            bubbles: true,
            cancelable: true
        }));

        messageInput.dispatchEvent(new KeyboardEvent('keyup', {
            key: 'Enter',
            code: 'Enter',
            keyCode: 13,
            which: 13,
            bubbles: true
        }));
        return 'enter';
    };

    var verifyMessageSent = function (messageInput, preFailCount, preChatError) {
        var checkpoints = [800, 1800, 3000];
        var checkAt = function (index, prevMs) {
            var targetMs = checkpoints[index];
            setTimeout(function () {
                var isFinal = (index === checkpoints.length - 1);
                var currentChatError = matchChatSendError(getChatAreaText());
                if (currentChatError && currentChatError !== preChatError) {
                    log('[VERIFY] New chat error detected after send: ' + currentChatError);
                    reportError(currentChatError);
                    return;
                }
                var postFailCount = countFailureIndicators();
                if (postFailCount > preFailCount) {
                    log('[VERIFY] Failure indicator count increased (' + preFailCount + ' -> ' + postFailCount + ')');
                    reportError('Message failed to send on TikTok');
                    return;
                }
                var remaining = normalizeComposerText(messageInput.textContent || '');
                log('[VERIFY] Checkpoint ' + targetMs + 'ms remainingLen=' + remaining.length);
                if (remaining.length === 0) {
                    reportSuccess();
                    return;
                }
                if (isFinal) {
                    var btn = findSendButton();
                    log('[VERIFY] Composer still contains text after ' + targetMs + 'ms (sendBtnDisabled=' + isSendButtonDisabled(btn) + ')');
                    reportError('Message stayed in input box (send did not submit)');
                    return;
                }
                checkAt(index + 1, targetMs);
            }, targetMs - prevMs);
        };
        checkAt(0, 0);
    };

    // ── Result Reporting ─────────────────────────────────────────────────────

    var reportSuccess = function () {
        log('[RESULT] SUCCESS — Message sent to ' + userName);
        if (typeof StreakApp !== 'undefined') {
            StreakApp.onMessageSent(userName, true, '');
        }
    };

    var reportError = function (errorMessage) {
        log('[RESULT] FAIL — ' + errorMessage);
        if (typeof StreakApp !== 'undefined') {
            StreakApp.onMessageSent(userName, false, errorMessage);
        }
    };

    // ── Chat Processing ──────────────────────────────────────────────────────

    // Read only the logged-in user's own account info from app context or nav self-profile.
    // Never falls back to the open chat header or a friend's profile page.
    var reportCurrentUser = function () {
        if (typeof StreakApp === 'undefined' || typeof StreakApp.onCurrentUser !== 'function') return;
        var username = '';
        var avatarUrl = '';
        try {
            // The window property of this name is the script element itself, so parse its JSON.
            var node = document.getElementById('__UNIVERSAL_DATA_FOR_REHYDRATION__');
            var data = node ? JSON.parse(node.textContent) : null;
            var user = data && data.__DEFAULT_SCOPE__ && data.__DEFAULT_SCOPE__['webapp.app-context'] && data.__DEFAULT_SCOPE__['webapp.app-context'].user;
            if (user && user.uniqueId) {
                username = String(user.uniqueId).trim().replace(/^@+/, '');
                var pictureCandidates = [user.avatarUri, user.avatarThumb, user.avatarMedium, user.avatarLarger];
                for (var p = 0; p < pictureCandidates.length && !avatarUrl; p++) {
                    var candidate = pictureCandidates[p];
                    var values = Array.isArray(candidate) ? candidate : [candidate];
                    for (var v = 0; v < values.length; v++) {
                        if (typeof values[v] === 'string' && values[v].trim()) { avatarUrl = values[v].trim(); break; }
                    }
                }
            }
        } catch (e) { }
        if (!username) {
            var nav = document.querySelector('[data-e2e="nav-profile"]') || document.querySelector('nav a[href*="/@"], header a[href*="/@"]');
            var anchor = nav && (nav.tagName === 'A' ? nav : nav.querySelector('a[href*="/@"]'));
            var href = anchor ? (anchor.getAttribute('href') || '') : '';
            var match = href.match(/\/@([^\/?#]+)/);
            if (match && match[1]) username = match[1];
            var iconBox = document.querySelector('[data-e2e="profile-icon"]') || document.querySelector('[data-e2e="nav-profile"]');
            var img = iconBox && (iconBox.tagName === 'IMG' ? iconBox : iconBox.querySelector('img'));
            if (img) avatarUrl = String(img.currentSrc || img.src || '');
        }
        if (username) StreakApp.onCurrentUser(username, avatarUrl);
    };

    var isOpenChatForTargetFriend = function () {
        if (isGroup) return false;
        var openUser = findCurrentChatUsername();
        if (!openUser) return false;
        return openUser.toLowerCase().trim().replace(/^@+/, '') === userName.toLowerCase().trim().replace(/^@+/, '');
    };

    var reportReplyStatus = function () {
        if (isGroup || !isOpenChatForTargetFriend() || typeof StreakApp === 'undefined' || typeof StreakApp.onReplyStatus !== 'function') return;
        var items = document.querySelectorAll('[data-e2e="dm-new-chat-item"]');
        var friendName = userName.toLowerCase();
        var known = false;
        var theirsLast = false;
        for (var i = 0; i < items.length; i++) {
            var avatar = items[i].querySelector('[data-e2e="chat-avatar"]');
            var link = avatar && (avatar.closest('a[href*="/@"]') || avatar.querySelector('a[href*="/@"]'));
            link = link || items[i].querySelector('a[href*="/@"]:not([href*="/video/"]):not([href*="/photo/"])');
            if (!link) continue;
            var sender = (link.getAttribute('href') || '').split('/@')[1].split(/[\/?#]/)[0].toLowerCase();
            known = true;
            theirsLast = sender === friendName;
        }
        if (known) StreakApp.onReplyStatus(userName, theirsLast);
    };

    var reportAvatar = function () {
        if (isGroup || !isOpenChatForTargetFriend() || typeof StreakApp === 'undefined' || typeof StreakApp.onFriendAvatar !== 'function') return;
        var box = document.querySelector('[data-e2e="top-chat-avatar"]');
        var img = box && (box.tagName === 'IMG' ? box : box.querySelector('img'));
        var src = img && (img.currentSrc || img.src);
        if (src) StreakApp.onFriendAvatar(userName, src);
    };

    // TikTok's web chat shows no flame, but the chat history holds its streak notices.
    // The list is reached through the client's own message manager; if TikTok changes it, nothing is reported.
    // Returns why nothing was reported, or an empty string once the notices are sent.
    var readStreak = function () {
        var item = document.querySelector('[data-e2e="dm-new-chat-item"]');
        if (!item) return 'no chat items';
        var key = Object.keys(item).find(function (k) { return k.indexOf('__reactFiber') === 0; });
        if (!key) return 'no react fiber';

        var queue = [], seen = new Set(), message = null;
        var push = function (value, depth) {
            if (!value || typeof value !== 'object' || seen.has(value) || value === window || value instanceof Node) return;
            seen.add(value);
            queue.push([value, depth]);
        };
        for (var fiber = item[key], up = 0; fiber && up < 30; fiber = fiber.return, up++) {
            push(fiber.memoizedProps, 0);
            for (var hook = fiber.memoizedState, h = 0; hook && h < 40; hook = hook.next, h++) push(hook.memoizedState, 0);
        }
        var skip = { _owner: 1, return: 1, child: 1, sibling: 1, alternate: 1 };
        for (var i = 0; i < queue.length && i < 60000 && !message; i++) {
            var value = queue[i][0], depth = queue[i][1];
            try {
                if (value.conversationId && value.createdAt && value.instance && value.instance.ctx) { message = value; break; }
                if (depth >= 12) continue;
                if (value instanceof Map || value instanceof Set) value.forEach(function (v) { push(v, depth + 1); });
                else Object.keys(value).forEach(function (k) { if (!skip[k]) push(value[k], depth + 1); });
            } catch (e) { }
        }
        if (!message) return 'no message object after ' + i + ' of ' + queue.length;
        if (!window.__LOADABLE_LOADED_CHUNKS__) return 'no chunk loader';

        var load = null;
        window.__LOADABLE_LOADED_CHUNKS__.push([['streakSaver' + Date.now()], {}, function (r) { load = r; }]);
        if (!load) return 'no module require';
        var ids = Object.keys(load.m), tokens = null;
        for (var n = 0; n < ids.length && !tokens; n++) {
            var source = String(load.m[ids[n]]);
            if (source.length > 20000 || source.indexOf('StreakPlugin') < 0 || source.indexOf('MessageManager') < 0 || source.indexOf('ConversationManager') < 0) continue;
            var exported = load(ids[n]);
            Object.keys(exported).forEach(function (k) {
                var o = exported[k];
                o = o && (o.MM || o);
                if (o && o.StreakPlugin !== undefined && o.MessageManager !== undefined) tokens = o;
            });
        }
        if (!tokens) return 'message manager not found in ' + ids.length + ' modules';

        var list = message.instance.ctx.resolve(tokens.MessageManager).getList(message.conversationId);
        list = Array.isArray(list) ? list : (list && list.messages) || [];
        var notices = list.filter(function (m) {
            return m && typeof m.content === 'string' && m.content.indexOf('streak_badge_streak_level') >= 0;
        }).map(function (m) { return { t: new Date(m.createdAt).getTime(), c: m.content }; });
        if (!notices.length) return 'no notices in ' + list.length + ' messages';
        StreakApp.onStreakNotices(userName, JSON.stringify(notices));
        log('[STREAK] reported ' + notices.length + ' notices from ' + list.length + ' messages');
        return '';
    };

    // The history can still be loading when the chat opens, so try a few times.
    var reportStreak = function (attempt) {
        if (isGroup || !isOpenChatForTargetFriend() || typeof StreakApp === 'undefined' || typeof StreakApp.onStreakNotices !== 'function') return;
        var reason;
        try { reason = readStreak(); } catch (e) { reason = 'error: ' + e.message; }
        if (!reason) return;
        log('[STREAK] attempt ' + attempt + ': ' + reason);
        if (attempt < 4) setTimeout(function () { reportStreak(attempt + 1); }, 400);
    };

    var sendMessageViaButton = function (waitedMs) {
        var waited = waitedMs || 0;
        var preChatError = matchChatSendError(getChatAreaText());
        if (preChatError === 'Message blocked by TikTok privacy settings') {
            log('[CHAT] Privacy block detected before send: ' + preChatError);
            reportError(preChatError);
            return;
        }

        var messageInput = findMessageInput();
        // The chat header renders before the history and the composer. Flame updates only need the history.
        var ready = messageInput || (readOnly && document.querySelector('[data-e2e="dm-new-chat-item"]'));
        if (!ready && waited < 8000) {
            setTimeout(function () { sendMessageViaButton(waited + 500); }, 500);
            return;
        }

        if (ready) {
            log('[CHAT] Chat ready after ' + waited + ' ms');
            try { reportCurrentUser(); } catch (e) { log('[SELF] ' + e.message); }
            if (!isGroup) {
                try { reportReplyStatus(); } catch (e) { log('[REPLY] ' + e.message); }
                try { reportAvatar(); } catch (e) { log('[AVATAR] ' + e.message); }
                try { reportStreak(1); } catch (e) { log('[STREAK] ' + e.message); }
            }
            if (readOnly) {
                log('[SYNC] Read only: nothing will be sent');
                setTimeout(function () {
                    if (typeof StreakApp !== 'undefined' && typeof StreakApp.onMessageSent === 'function') {
                        StreakApp.onMessageSent(userName, true, '');
                    }
                }, 2500);
                return;
            }
            typeMessage(messageInput, function () {
                var pasted = normalizeComposerText(messageInput.textContent || '');
                if (pasted.length === 0) {
                    log('[TYPE] Composer is empty after typing; aborting send');
                    reportError('Message stayed in input box (send did not submit)');
                    return;
                }
                var preFailCount = countFailureIndicators();
                var sendAction = sendMessage(messageInput);
                if (sendAction === 'disabled') {
                    var blocked = matchChatSendError(getChatAreaText());
                    reportError(blocked || 'Message stayed in input box (send did not submit)');
                    return;
                }
                verifyMessageSent(messageInput, preFailCount, preChatError);
            });
        } else {
            log(readOnly ? '[CHAT] Chat history did not load in time' : '[CHAT] Message input NOT found on page');
            reportError(readOnly ? 'Direct chat did not load in time' : 'Message input not found');
        }
    };

    var searchForUserInCurrentChat = function () {
        var currentName;
        if (isGroup) {
            currentName = findCurrentChatName();
            log('[CHAT] Current chat: "' + (currentName || '(DM)').substring(0, 50) + '" (group target: "' + userName + '")');
        } else {
            currentName = findCurrentChatUsername();
            log('[CHAT] Current chat username: "' + currentName + '" (target: "' + userName + '")');
        }

        if (currentName) {
            checkedUsernames[currentName.toLowerCase()] = true;
        }

        if (isTargetUser(currentName)) {
            found = true;
            log('[CHAT] MATCH — Found ' + (isGroup ? 'group' : 'target user'));
            sendMessageViaButton();
            return true;
        }

        return false;
    };

    var checkNextChat = function () {
        if (found || chatIndex >= chatItems.length) {
            if (!found) {
                log('[CHAT] Exhausted ' + chatItems.length + ' visible items (' + newItemsFound + ' new), trying scroll...');
                scrollAndRetry();
            }
            return;
        }

        var chatItem = chatItems[chatIndex];

        // Optimization: Detect type from list item before clicking to avoid unnecessary loads
        var itemAvatars = chatItem.querySelectorAll('img');
        var itemLinks = chatItem.querySelectorAll('a[href*="/@"]');

        if (isGroup) {
            // If searching for a group, but the list item has a clear profile link, it's a DM
            if (itemLinks.length > 0) {
                log('[CHAT] Item ' + (chatIndex + 1) + ' has profile link, skipping DM...');
                chatIndex++;
                setTimeout(checkNextChat, 10);
                return;
            }
        } else {
            // DM mode only pre-click optimization
            for (var i = 0; i < itemLinks.length; i++) {
                var href = itemLinks[i].getAttribute('href') || '';
                var match = href.match(/\/@([^\/]+)/);
                if (match && match[1]) {
                    var inlineUsername = match[1].toLowerCase().trim();
                    if (checkedUsernames[inlineUsername]) {
                        chatIndex++;
                        setTimeout(checkNextChat, 10);
                        return;
                    }
                    if (isTargetUser(match[1])) {
                        log('[CHAT] MATCH — Found @' + match[1] + ' in item ' + (chatIndex + 1) + ' (pre-click)');
                        chatItem.click();
                        found = true;
                        setTimeout(sendMessageViaButton, 1500);
                        return;
                    }
                    break;
                }
            }
        }

        log('[CHAT] Clicking item ' + (chatIndex + 1) + '/' + chatItems.length);
        chatItem.click();

        setTimeout(function () {
            var currentName;
            if (isGroup) {
                // Group mode: get header text, skip DMs (which have profile links)
                currentName = findCurrentChatName();
                if (currentName) {
                    log('[CHAT] Current chat: "' + currentName.substring(0, 50) + '" (group target: "' + userName + '")');
                } else {
                    // Has a profile link — this is a DM, skip it
                    var dmUser = findCurrentChatUsername();
                    if (dmUser) chatsIdentified++;
                    log('[CHAT] Skipping DM: @' + dmUser);
                    if (dmUser) checkedUsernames[dmUser.toLowerCase()] = true;
                    chatIndex++;
                    checkNextChat();
                    return;
                }
            } else {
                // DM mode: get username from header
                currentName = findCurrentChatUsername();
                log('[CHAT] Current chat username: "' + currentName + '" (target: "' + userName + '")');
            }

            var nameKey = currentName ? currentName.toLowerCase().trim() : '';

            if (nameKey && checkedUsernames[nameKey]) {
                chatIndex++;
                checkNextChat();
                return;
            }

            if (nameKey) {
                checkedUsernames[nameKey] = true;
                newItemsFound++;
                chatsIdentified++;
            }

            if (isTargetUser(currentName)) {
                found = true;
                log('[CHAT] MATCH — Found ' + (isGroup ? 'group' : 'target user') + ': "' + currentName + '"');
                sendMessageViaButton();
                return;
            }

            chatIndex++;
            checkNextChat();
        }, 1500);
    };

    var notifyDirectStatus = function (status, detail) {
        if (typeof StreakApp !== 'undefined' && typeof StreakApp.onDirectStatus === 'function') {
            StreakApp.onDirectStatus(userName, status, detail || '');
        }
    };

    var isInsideNavContainer = function (el) {
        if (!el) {
            return false;
        }
        if (typeof el.closest === 'function') {
            return !!el.closest('nav, header, [role="navigation"], [data-e2e*="nav-"], [class*="SideNav"], [class*="NavBar"]');
        }
        return false;
    };

    var isElementVisible = function (el) {
        if (!el) {
            return false;
        }
        if (typeof el.getBoundingClientRect === 'function') {
            var rect = el.getBoundingClientRect();
            if (!rect || rect.width <= 0 || rect.height <= 0) {
                return false;
            }
        }
        if (typeof window.getComputedStyle === 'function') {
            var style = window.getComputedStyle(el);
            if (style && (style.display === 'none' || style.visibility === 'hidden' || style.opacity === '0')) {
                return false;
            }
        }
        return true;
    };

    var parseTikTokMessagesUrl = function (href) {
        if (!href) {
            return null;
        }
        try {
            var parsed = new URL(href, window.location.origin);
            var host = (parsed.hostname || '').toLowerCase();
            var isTikTokHost = (host === 'tiktok.com' || host.endsWith('.tiktok.com'));
            var isHttp = (parsed.protocol === 'https:' || parsed.protocol === 'http:');
            if (!isTikTokHost || !isHttp) {
                return null;
            }
            var path = parsed.pathname || '';
            if (path !== '/messages' && path.indexOf('/messages/') !== 0) {
                return null;
            }
            return parsed;
        } catch (e) {
            return null;
        }
    };

    var hasDirectMessageTarget = function (parsedUrl) {
        if (!parsedUrl) {
            return false;
        }
        var path = parsedUrl.pathname || '';
        if (path !== '/messages' && path !== '/messages/') {
            return path.indexOf('/messages/') === 0 && path.length > '/messages/'.length;
        }
        var hasTargetParam = false;
        if (parsedUrl.searchParams && typeof parsedUrl.searchParams.forEach === 'function') {
            parsedUrl.searchParams.forEach(function (value, key) {
                if ((key || '').toLowerCase() !== 'lang' && (value || '').trim().length > 0) {
                    hasTargetParam = true;
                }
            });
        }
        return hasTargetParam;
    };

    var isSafePriority1Control = function (el) {
        if (!el || (el.tagName || '').toUpperCase() !== 'A') {
            return true;
        }
        var href = (el.getAttribute('href') || '').trim();
        if (!href || href === '#') {
            return true;
        }
        return !!parseTikTokMessagesUrl(href);
    };

    var isUnsafeOrGenericLink = function (el) {
        if (!el || (el.tagName || '').toUpperCase() !== 'A') {
            return false;
        }
        var href = (el.getAttribute('href') || '').trim();
        if (!href || href === '#') {
            return false;
        }
        var parsed = parseTikTokMessagesUrl(href);
        if (!parsed || !hasDirectMessageTarget(parsed)) {
            return true;
        }
        return false;
    };

    var normalizeButtonText = function (el) {
        if (!el) {
            return '';
        }
        return (el.innerText || el.textContent || '').replace(/\s+/g, ' ').trim().toLowerCase();
    };

    var dumpProfileButtonDiagnostics = function () {
        dumpDataE2eValues();
        var controls = document.querySelectorAll('button, a[href*="/messages"]');
        var labels = [];
        for (var i = 0; i < controls.length && labels.length < 20; i++) {
            var el = controls[i];
            if (isInsideNavContainer(el) || !isElementVisible(el)) {
                continue;
            }
            var text = normalizeButtonText(el).substring(0, 40);
            var e2e = el.getAttribute('data-e2e') || '';
            var href = el.getAttribute('href') || '';
            labels.push(el.tagName + '[e2e=' + e2e + ',text="' + text + '",href=' + href.substring(0, 40) + ']');
        }
        log('[DIRECT-PROFILE] Visible controls (' + labels.length + '): ' + labels.join(' | '));
    };

    var findProfileMessageButton = function () {
        var i;
        var j;
        var el;
        var priority1 = document.querySelectorAll('[data-e2e="message-button"], [data-e2e*="message-btn"]');
        for (i = 0; i < priority1.length; i++) {
            el = priority1[i];
            if (!isInsideNavContainer(el) && isElementVisible(el) && isSafePriority1Control(el)) {
                log('[DIRECT] Found Message button via priority 1 selector');
                return { el: el, allowGenericMessagesAnchor: true };
            }
        }

        var containers = document.querySelectorAll('[data-e2e="user-page"], [data-e2e="user-detail"], main');
        for (i = 0; i < containers.length; i++) {
            var links = containers[i].querySelectorAll('a[href*="/messages"]');
            for (j = 0; j < links.length; j++) {
                el = links[j];
                if (!isInsideNavContainer(el) && isElementVisible(el)) {
                    var parsedLink = parseTikTokMessagesUrl(el.getAttribute('href'));
                    if (hasDirectMessageTarget(parsedLink)) {
                        log('[DIRECT] Found Message link via priority 2 selector');
                        return { el: el, allowGenericMessagesAnchor: false };
                    }
                }
            }
        }

        var allowedLabels = [
            'message',
            'send message',
            'mensaje',
            'enviar mensaje',
            'envoyer un message'
        ];
        for (i = 0; i < containers.length; i++) {
            var candidates = containers[i].querySelectorAll('button, a');
            for (j = 0; j < candidates.length; j++) {
                el = candidates[j];
                if (!isInsideNavContainer(el) && isElementVisible(el) && !isUnsafeOrGenericLink(el)) {
                    var text = normalizeButtonText(el);
                    if (allowedLabels.indexOf(text) !== -1) {
                        log('[DIRECT] Found Message control via priority 3 label: "' + text + '"');
                        return { el: el, allowGenericMessagesAnchor: false };
                    }
                }
            }
        }

        return null;
    };

    var matchUnavailableText = function (rawText) {
        var text = (rawText || '').toLowerCase();
        if (!text) {
            return '';
        }
        var privatePhrases = [
            'this account is private',
            'private account',
            'cuenta privada',
            'compte privé',
            'compte prive'
        ];
        var notFoundPhrases = [
            'couldn\'t find this account',
            'could not find this account',
            'account not found',
            'user not found',
            'no se pudo encontrar esta cuenta',
            'cuenta no encontrada',
            'compte introuvable',
            'impossible de trouver ce compte'
        ];
        var i;
        for (i = 0; i < notFoundPhrases.length; i++) {
            if (text.indexOf(notFoundPhrases[i]) !== -1) {
                return 'Profile not found';
            }
        }
        for (i = 0; i < privatePhrases.length; i++) {
            if (text.indexOf(privatePhrases[i]) !== -1) {
                return 'This account is private';
            }
        }
        return '';
    };

    var detectProfileUnavailableReason = function (allowBodyFallback) {
        var privateNode = document.querySelector('[data-e2e="user-private-account"]');
        if (privateNode && isElementVisible(privateNode)) {
            return 'This account is private';
        }
        var containers = document.querySelectorAll('[data-e2e="error-page"], [class*="ErrorContainer"], [class*="EmptyState"], [data-e2e="user-private-account"]');
        for (var i = 0; i < containers.length; i++) {
            if (isElementVisible(containers[i])) {
                var containerReason = matchUnavailableText(containers[i].innerText || containers[i].textContent || '');
                if (containerReason) {
                    return containerReason;
                }
            }
        }
        if (allowBodyFallback) {
            var bodyText = (document.body && document.body.innerText) || '';
            return matchUnavailableText(bodyText);
        }
        return '';
    };

    var activateProfileMessageButton = function (match) {
        var btn = match.el;
        var allowGenericMessagesAnchor = !!match.allowGenericMessagesAnchor;
        var isAnchor = ((btn.tagName || '').toUpperCase() === 'A');
        var rawHref = isAnchor ? (btn.getAttribute('href') || '').trim() : '';
        var hasRealHref = (isAnchor && rawHref.length > 0 && rawHref !== '#');
        var parsedHref = hasRealHref ? parseTikTokMessagesUrl(rawHref) : null;
        var hasTarget = hasDirectMessageTarget(parsedHref);
        if (hasRealHref && (!parsedHref || (!hasTarget && !allowGenericMessagesAnchor))) {
            log('[DIRECT] SAFETY ABORT: Refusing unsafe or generic anchor href: ' + rawHref);
            return;
        }
        var isBlankTarget = (isAnchor && (btn.getAttribute('target') || '').toLowerCase() === '_blank');
        notifyDirectStatus('opening_chat', '');
        setTimeout(function () {
            if (isBlankTarget && parsedHref && hasTarget) {
                log('[DIRECT] Navigating in-place to target="_blank" messages URL: ' + parsedHref.href);
                window.location.href = parsedHref.href;
            } else {
                log('[DIRECT] Clicking profile Message button');
                btn.click();
            }
        }, 100);
    };

    var runDirectProfilePhase = function () {
        var checkpoints = [2000, 5000, 10000];
        var checkAt = function (index, prevMs) {
            var targetMs = checkpoints[index];
            var waitMs = targetMs - prevMs;
            setTimeout(function () {
                var isFinal = (index === checkpoints.length - 1);
                log('[DIRECT-PROFILE] Checkpoint ' + (targetMs / 1000) + 's for @' + userName);
                var btnMatch = findProfileMessageButton();
                if (btnMatch) {
                    activateProfileMessageButton(btnMatch);
                    return;
                }
                var unavailableReason = detectProfileUnavailableReason(isFinal);
                if (unavailableReason) {
                    log('[DIRECT-PROFILE] Unavailable reason detected: ' + unavailableReason);
                    reportError(unavailableReason);
                    return;
                }
                if (isFinal) {
                    log('[DIRECT-PROFILE] Message button not found after 10s');
                    dumpProfileButtonDiagnostics();
                    reportError('Direct message button not found on profile');
                    return;
                }
                checkAt(index + 1, targetMs);
            }, waitMs);
        };
        log('[DIRECT-PROFILE] Waiting for Message button on @' + userName + ' profile...');
        checkAt(0, 0);
    };

    var runDirectChatPhase = function () {
        var pollIntervalMs = 1000;
        var maxWaitMs = 10000;
        var elapsedMs = 0;
        var targetLower = userName.trim().replace(/^@+/, '').toLowerCase();

        var poll = function () {
            var currentChatUser = findCurrentChatUsername();
            if (currentChatUser) {
                var currentLower = currentChatUser.trim().replace(/^@+/, '').toLowerCase();
                if (currentLower === targetLower) {
                    log('[DIRECT-CHAT] Verified chat matches @' + userName);
                    found = true;
                    sendMessageViaButton();
                    return;
                }
                log('[DIRECT-CHAT] SAFETY ABORT: Opened chat @' + currentChatUser + ' does not match target @' + userName);
                reportError('Opened chat does not match target user');
                return;
            }
            if (elapsedMs >= maxWaitMs) {
                log('[DIRECT-CHAT] Chat header did not load within 10s');
                reportError('Direct chat did not load in time');
                return;
            }
            elapsedMs += pollIntervalMs;
            setTimeout(poll, pollIntervalMs);
        };

        log('[DIRECT-CHAT] Polling for verified chat header for @' + userName + '...');
        poll();
    };

    // ── Initialization with Checkpoint Retries ───────────────────────────────

    var init = function () {
        try {
            if (userName.startsWith('@')) {
                userName = userName.replace(/^@+/, '');
            }

            log('[INIT] Starting automation initialization...');
            dumpEnvironment();
            log('[INIT] Target user: ' + userName);

            if (directMode) {
                log('[INIT] Direct mode active (phase=' + directPhase + ')');
                if (directPhase === 'profile') {
                    runDirectProfilePhase();
                    return;
                }
                if (directPhase === 'chat') {
                    runDirectChatPhase();
                    return;
                }
                reportError('Unknown direct mode phase: ' + directPhase);
                return;
            }

            // Pre-check: if the target chat is already open (e.g. when re-injecting between friends)
            var preCheckName = isGroup ? findCurrentChatName() : findCurrentChatUsername();
            if (preCheckName && isTargetUser(preCheckName)) {
                log('[INIT] Target ' + (isGroup ? 'group' : 'chat') + ' already open: ' + preCheckName);
                found = true;
                setTimeout(sendMessageViaButton, 500);
                return;
            }

            log('[INIT] Waiting 4s for page stabilization...');
            setTimeout(function () {
                // ── Checkpoint: 4 seconds ──
                log('[CHECKPOINT-4S] Checking for chat items (attempt 1)...');
                chatItems = findChatItems();
                log('[CHECKPOINT-4S] Found ' + chatItems.length + ' chat items');

                if (chatItems.length > 0) {
                    log('[CHECKPOINT-4S] Items found, starting chat scan');
                    checkNextChat();
                    return;
                }

                // Zero items — run diagnostics and retry
                log('[CHECKPOINT-4S] Zero items found, running full diagnostics...');
                dumpFullDiagnostics();
                log('[CHECKPOINT-4S] Scheduling retry in 6 more seconds...');

                setTimeout(function () {
                    // ── Checkpoint: 10 seconds total ──
                    log('[CHECKPOINT-10S] Checking for chat items (attempt 2 after 10s total)...');
                    chatItems = findChatItems();
                    log('[CHECKPOINT-10S] Found ' + chatItems.length + ' chat items');

                    if (chatItems.length > 0) {
                        log('[CHECKPOINT-10S] Items found on retry, starting chat scan');
                        checkNextChat();
                        return;
                    }

                    log('[CHECKPOINT-10S] Still zero items after 10s, running full diagnostics again...');
                    dumpFullDiagnostics();
                    log('[CHECKPOINT-10S] Giving up - reporting error');
                    reportError('No chat items found after 10s wait');

                }, 6000);

            }, 4000);

        } catch (e) {
            log('[INIT] EXCEPTION: ' + e.message);
            reportError('Error: ' + e.message);
        }
    };

    // Start the automation
    init();
})();