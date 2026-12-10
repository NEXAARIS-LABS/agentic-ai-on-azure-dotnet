// The chat page's small helpers. The page works without them, apart from copying: Enter in the composer sends,
// Shift+Enter starts a new line, the composer grows to about five lines, and the page follows a streaming answer
// until the reader scrolls up, when a button offers to jump back to the latest text.
(() => {
  "use strict";

  const nearBottom = 80;
  let following = true;
  let scheduled = false;

  const atBottom = () => window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - nearBottom;

  const grow = (composer) => {
    composer.style.height = "auto";
    composer.style.height = `${composer.scrollHeight + 2}px`;
  };

  const jumpButton = () => document.getElementById("jump-to-latest");

  // A question kept while the person signs in again. Session storage keeps it in this browser tab only, and it is
  // taken back, and removed, as soon as the chat page loads again.
  const draftKey = "agenticai-draft";

  const scrollToEnd = () => window.scrollTo({ top: document.documentElement.scrollHeight, behavior: "auto" });

  // Only an answer that is still arriving is followed, so opening a source or the steps never moves the page.
  const replying = () => document.getElementById("conversation")?.getAttribute("aria-busy") === "true";

  const update = () => {
    scheduled = false;
    const button = jumpButton();
    if (!replying()) {
      if (button && atBottom()) {
        button.hidden = true;
      }
    } else if (following) {
      scrollToEnd();
      if (button) {
        button.hidden = true;
      }
    } else if (button && !atBottom()) {
      button.hidden = false;
    }
  };

  document.addEventListener("keydown", (event) => {
    const composer = event.target;
    if (!(composer instanceof HTMLTextAreaElement) || composer.id !== "question") {
      return;
    }

    if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      if (composer.value.trim().length > 0) {
        composer.form?.requestSubmit();
      }
    }
  });

  document.addEventListener("input", (event) => {
    if (event.target instanceof HTMLTextAreaElement && event.target.id === "question") {
      grow(event.target);
    }
  });

  // Sending a question follows its answer.
  document.addEventListener("submit", (event) => {
    if (event.target instanceof HTMLFormElement && event.target.id === "composer") {
      following = true;
    }
  }, true);

  document.addEventListener("click", (event) => {
    if (event.target instanceof Element && event.target.closest("a[data-keep-draft]")) {
      const text = document.getElementById("question")?.value ?? "";
      try {
        if (text.trim().length > 0) {
          sessionStorage.setItem(draftKey, text);
        }
      } catch {
        // Storage can be turned off. The link still works; the question just isn't kept.
      }
    }

    if (event.target instanceof Element && event.target.closest("#jump-to-latest")) {
      // Scrolls even when the answer has finished since the button appeared.
      following = true;
      scrollToEnd();
      event.target.closest("#jump-to-latest").hidden = true;
      document.getElementById("question")?.focus();
    }
  });

  window.addEventListener("scroll", () => {
    following = atBottom();
    if (following) {
      const button = jumpButton();
      if (button) {
        button.hidden = true;
      }
    }
  }, { passive: true });

  new MutationObserver(() => {
    if (!scheduled && document.getElementById("conversation")) {
      scheduled = true;
      requestAnimationFrame(update);
    }
  }).observe(document.body, { childList: true, subtree: true, characterData: true });

  window.chat = {
    // After the page changes the composer's text: fit it to the text and put the cursor at the end.
    composer(element) {
      if (!(element instanceof HTMLTextAreaElement)) {
        return;
      }

      grow(element);
      if (!element.disabled) {
        element.focus();
        element.setSelectionRange(element.value.length, element.value.length);
      }
    },

    focus(id) {
      document.getElementById(id)?.focus();
    },

    takeDraft() {
      try {
        const text = sessionStorage.getItem(draftKey);
        sessionStorage.removeItem(draftKey);
        return text;
      } catch {
        return null;
      }
    },

    async copy(text) {
      try {
        await navigator.clipboard.writeText(text);
        return true;
      } catch {
        return false;
      }
    },
  };
})();
