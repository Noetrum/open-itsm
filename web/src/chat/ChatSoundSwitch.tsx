import { Volume2, VolumeX } from "lucide-react";
import { Button } from "@/components/ui/button";
import { playChatSound, useChatSound } from "./chatSound";
import { t } from "@/i18n/i18n";

/** Turns the chat sound on and off for this browser. Turning it on plays it, to hear what it's like. */
export function ChatSoundSwitch() {
  const [on, setOn] = useChatSound();
  return (
    <Button
      size="sm"
      variant="ghost"
      aria-pressed={on}
      onClick={() => {
        setOn(!on);
        if (!on) playChatSound();
      }}
    >
      {on ? <Volume2 aria-hidden="true" /> : <VolumeX aria-hidden="true" />}
      {on ? t("Sound on") : t("Sound off")}
    </Button>
  );
}
